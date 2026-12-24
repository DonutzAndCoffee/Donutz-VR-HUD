#include "IpcServer.h"
#include "Logging.h"

#include <windows.h>

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstring>
#include <mutex>
#include <thread>
#include <unordered_map>

// See ../Shared/OverlayIpcContract.cs for the message layout this pipe
// server parses. Accepts a single client connection and reads
// length-prefixed messages, updating an in-memory panel table that
// HookedFunctions::Hook_xrEndFrame consults to build composition layer
// quads.
namespace
{
	constexpr wchar_t kPipeName[] = L"\\\\.\\pipe\\DonutzVrHudOverlay";

	std::atomic<bool> g_running{ false };
	std::thread g_serverThread;

	// Panels keyed by the raw 16-byte GUID, compared via memcmp through a
	// small helper key type so we can use it in an unordered_map.
	struct GuidKey
	{
		uint8_t bytes[16];
		bool operator==(const GuidKey& other) const
		{
			return std::memcmp(bytes, other.bytes, sizeof(bytes)) == 0;
		}
	};
	struct GuidKeyHash
	{
		size_t operator()(const GuidKey& key) const
		{
			// Simple FNV-1a over the 16 bytes.
			size_t hash = 1469598103934665603ull;
			for (uint8_t b : key.bytes)
			{
				hash ^= b;
				hash *= 1099511628211ull;
			}
			return hash;
		}
	};

	std::mutex g_stateMutex;
	std::unordered_map<GuidKey, IpcServer::PanelState, GuidKeyHash> g_panels;
	std::unordered_map<GuidKey, std::chrono::steady_clock::time_point, GuidKeyHash> g_transientPanelHeartbeats;
	std::atomic<bool> g_recenterRequested{ false };
	std::atomic<bool> g_editModeActive{ false };
	IpcServer::LedColors g_ledColors{};
	std::chrono::steady_clock::time_point g_ledUpdated{};
	std::mutex g_motionMutex;
	IpcServer::MotionTelemetry g_motionTelemetry{};
	std::chrono::steady_clock::time_point g_motionUpdated{};
	std::mutex g_timingMutex;
	IpcServer::FrameTimingPayload g_frameTiming{};
	std::chrono::steady_clock::time_point g_timingUpdated{};
	IpcServer::PerformancePayload g_performance{};
	std::chrono::steady_clock::time_point g_performanceUpdated{};
	std::atomic<ULONGLONG> g_performanceRequested{};

	// Outgoing (server -> client) message queue, drained by ServerLoop's
	// per-connection loop right after each read attempt. A dedicated write
	// mutex/handle pair is kept separate from the read path since
	// ReadFile/WriteFile on the same duplex pipe handle from different
	// threads is safe, but the current pipe handle must be visible to
	// whichever thread queues a message (ControllerInput.cpp's OpenXR frame
	// thread), not just the pipe server thread itself.
	std::mutex g_writeMutex;
	HANDLE g_activeClientPipe = INVALID_HANDLE_VALUE;

	bool WriteMessage(IpcServer::MessageType type, const void* payload, uint32_t payloadSize)
	{
		std::lock_guard<std::mutex> lock(g_writeMutex);
		if (g_activeClientPipe == INVALID_HANDLE_VALUE)
		{
			return false;
		}

		BYTE header[5];
		header[0] = static_cast<BYTE>(type);
		std::memcpy(header + 1, &payloadSize, sizeof(payloadSize));

		DWORD written = 0;
		if (!WriteFile(g_activeClientPipe, header, sizeof(header), &written, nullptr) || written != sizeof(header))
		{
			return false;
		}

		if (payloadSize > 0)
		{
			if (!WriteFile(g_activeClientPipe, payload, payloadSize, &written, nullptr) || written != payloadSize)
			{
				return false;
			}
		}

		return true;
	}

	GuidKey ToKey(const IpcServer::PanelIdBytes& id)
	{
		GuidKey key;
		std::memcpy(key.bytes, id.bytes, sizeof(key.bytes));
		return key;
	}

	bool ReadExact(HANDLE pipe, void* buffer, DWORD size)
	{
		BYTE* dest = static_cast<BYTE*>(buffer);
		DWORD totalRead = 0;
		while (totalRead < size)
		{
			DWORD bytesRead = 0;
			if (!ReadFile(pipe, dest + totalRead, size - totalRead, &bytesRead, nullptr) || bytesRead == 0)
			{
				return false;
			}
			totalRead += bytesRead;
		}
		return true;
	}

	void HandleSetPanelTransform(const IpcServer::SetPanelTransformPayload& payload)
	{
		std::lock_guard<std::mutex> lock(g_stateMutex);
		auto key = ToKey(payload.panelId);
		auto& panel = g_panels[key];
		panel.panelId = payload.panelId;
		panel.enabled = payload.enabled != 0;
		panel.positionX = payload.positionX;
		panel.positionY = payload.positionY;
		panel.positionZ = payload.positionZ;
		panel.rotationDegX = payload.rotationDegX;
		panel.rotationDegY = payload.rotationDegY;
		panel.rotationDegZ = payload.rotationDegZ;
		panel.widthMeters = payload.widthMeters;
		panel.heightMeters = payload.heightMeters;
		panel.headLocked = payload.headLocked != 0;
		panel.opaqueBackground = payload.opaqueBackground != 0;
		panel.nonInteractive = payload.nonInteractive != 0;
	}

	void HandleUpdateFrame(const IpcServer::UpdateFramePayload& payload)
	{
		std::lock_guard<std::mutex> lock(g_stateMutex);
		auto key = ToKey(payload.panelId);
		auto it = g_panels.find(key);
		if (it == g_panels.end())
		{
			return;
		}
		// The name array may not be null-terminated if the sender filled it
		// completely; clamp defensively to kSharedHandleNameLength.
		size_t nameLen = 0;
		while (nameLen < IpcServer::kSharedHandleNameLength && payload.sharedHandleName[nameLen] != L'\0')
		{
			++nameLen;
		}
		it->second.sharedHandleName.assign(payload.sharedHandleName, nameLen);
		it->second.frameWidth = payload.width;
		it->second.frameHeight = payload.height;
		it->second.hasFrame = true;
		++it->second.frameSequence;
	}

	void HandleRemovePanel(const IpcServer::RemovePanelPayload& payload)
	{
		std::lock_guard<std::mutex> lock(g_stateMutex);
		g_transientPanelHeartbeats.erase(ToKey(payload.panelId));
		g_panels.erase(ToKey(payload.panelId));
	}

	void HandleMessage(IpcServer::MessageType type, const std::vector<BYTE>& payload)
	{
		switch (type)
		{
		case IpcServer::MessageType::SetPanelTransform:
			if (payload.size() >= sizeof(IpcServer::SetPanelTransformPayload))
			{
				IpcServer::SetPanelTransformPayload msg;
				std::memcpy(&msg, payload.data(), sizeof(msg));
				HandleSetPanelTransform(msg);
			}
			break;
		case IpcServer::MessageType::UpdateFrame:
			if (payload.size() >= sizeof(IpcServer::UpdateFramePayload))
			{
				IpcServer::UpdateFramePayload msg;
				std::memcpy(&msg, payload.data(), sizeof(msg));
				HandleUpdateFrame(msg);
			}
			break;
		case IpcServer::MessageType::RemovePanel:
			if (payload.size() >= sizeof(IpcServer::RemovePanelPayload))
			{
				IpcServer::RemovePanelPayload msg;
				std::memcpy(&msg, payload.data(), sizeof(msg));
				HandleRemovePanel(msg);
			}
			break;
		case IpcServer::MessageType::Recenter:
			g_recenterRequested = true;
			break;
		case IpcServer::MessageType::TransientPanelHeartbeat:
			if (payload.size() == sizeof(IpcServer::PanelIdBytes))
			{
				IpcServer::PanelIdBytes id;
				std::memcpy(&id, payload.data(), sizeof(id));
				std::lock_guard<std::mutex> lock(g_stateMutex);
				g_transientPanelHeartbeats[ToKey(id)] = std::chrono::steady_clock::now();
			}
			else Logging::Log("IpcServer: invalid transient panel heartbeat payload size.");
			break;
		case IpcServer::MessageType::SetVisorParams:
			Logging::Log("IpcServer: SetVisorParams message, payload=" + std::to_string(payload.size()) +
				" expected=" + std::to_string(sizeof(IpcServer::SetVisorParamsPayload)));
			if (payload.size() >= sizeof(IpcServer::SetVisorParamsPayload))
			{
				IpcServer::SetVisorParamsPayload msg;
				std::memcpy(&msg, payload.data(), sizeof(msg));
				std::lock_guard<std::mutex> lock(g_stateMutex);
				auto& panel = g_panels[ToKey(msg.panelId)];
				panel.panelId = msg.panelId;
				panel.isVisor = true;
				panel.visor = msg.params;
				Logging::Log("IpcServer: visor params received.");
			}
			break;
		case IpcServer::MessageType::SetHousingParams:
			if (payload.size() >= sizeof(IpcServer::SetHousingParamsPayload))
			{
				IpcServer::SetHousingParamsPayload msg;
				std::memcpy(&msg, payload.data(), sizeof(msg));
				std::lock_guard<std::mutex> lock(g_stateMutex);
				auto& panel = g_panels[ToKey(msg.panelId)];
				panel.panelId = msg.panelId;
				panel.hasHousing = msg.enabled != 0;
				msg.params.logoPath[std::size(msg.params.logoPath) - 1] = L'\0';
				msg.params.bezelTopMm = std::clamp(msg.params.bezelTopMm, 0.0f, 100.0f);
				msg.params.bezelBottomMm = std::clamp(msg.params.bezelBottomMm, 0.0f, 100.0f);
				msg.params.bezelLeftMm = std::clamp(msg.params.bezelLeftMm, 0.0f, 100.0f);
				msg.params.bezelRightMm = std::clamp(msg.params.bezelRightMm, 0.0f, 100.0f);
				msg.params.logoWidthMm = std::clamp(msg.params.logoWidthMm, 5.0f, 100.0f);
				if (msg.params.logoPosition > 5) msg.params.logoPosition = 0;
				msg.params.motionStrength = std::isfinite(msg.params.motionStrength)
					? std::clamp(msg.params.motionStrength, 0.0f, 1.0f) : 0.0f;
				panel.housing = msg.params;
				Logging::Log(std::string("IpcServer: housing params received, enabled=") + (panel.hasHousing ? "1" : "0"));
			}
			else
			{
				Logging::Log("IpcServer: SetHousingParams payload too small (" + std::to_string(payload.size()) +
					" < " + std::to_string(sizeof(IpcServer::SetHousingParamsPayload)) + ")");
			}
			break;
		case IpcServer::MessageType::SetHousingProfile:
			if (payload.size() >= sizeof(IpcServer::SetHousingProfileHeader))
			{
				IpcServer::SetHousingProfileHeader header;
				std::memcpy(&header, payload.data(), sizeof(header));
				const size_t available = (payload.size() - sizeof(header)) / sizeof(IpcServer::HousingProfilePoint);
				const size_t count = (std::min)(static_cast<size_t>(header.pointCount), available);
				IpcServer::HousingProfile profile;
				profile.frontCornerRadiusMm = header.frontCornerRadiusMm;
				profile.backCornerRadiusMm = header.backCornerRadiusMm;
				profile.cornerSegments = (std::max)(1u, (std::min)(32u, static_cast<uint32_t>(header.cornerSegments)));
				profile.points.resize(count);
				if (count > 0)
				{
					std::memcpy(profile.points.data(), payload.data() + sizeof(header), count * sizeof(IpcServer::HousingProfilePoint));
				}
				std::lock_guard<std::mutex> lock(g_stateMutex);
				auto& panel = g_panels[ToKey(header.panelId)];
				panel.panelId = header.panelId;
				profile.revision = panel.housingProfile.revision + 1;
				panel.housingProfile = std::move(profile);
				Logging::Log("IpcServer: housing profile received, points=" + std::to_string(count) + ".");
			}
			break;
		case IpcServer::MessageType::SetHousingLeds:
			if (payload.size() == sizeof(IpcServer::SetHousingLedsPayload) || payload.size() == 45 || payload.size() == 44)
			{
				IpcServer::SetHousingLedsPayload msg{};
				std::memcpy(&msg, payload.data(), payload.size());
				bool edgesValid = true;
				for (const auto& edge : msg.params.edges)
				{
					if (edge.enabled && (edge.count < 1 || edge.count > 64 || edge.firstIndex + edge.count > 256))
					{
						edgesValid = false;
					}
				}
				if (!edgesValid || static_cast<uint8_t>(msg.params.shape) > static_cast<uint8_t>(IpcServer::HousingLedShape::Square) ||
					!std::isfinite(msg.params.brightness) || !std::isfinite(msg.params.width) || !std::isfinite(msg.params.size) ||
					msg.params.brightness < 0 || msg.params.brightness > 1 || msg.params.width < 0.1f || msg.params.width > 1 ||
					msg.params.size < 0.25f || msg.params.size > 2.0f)
				{
					Logging::Log("IpcServer: invalid housing LED configuration.");
					break;
				}
				std::lock_guard<std::mutex> lock(g_stateMutex);
				auto& panel = g_panels[ToKey(msg.panelId)];
				panel.panelId = msg.panelId;
				panel.housingLeds = msg.params;
			}
			else Logging::Log("IpcServer: invalid housing LED payload size.");
			break;
		case IpcServer::MessageType::UpdateLedColors:
			{
				uint16_t count = 0;
				if (payload.size() >= sizeof(count)) std::memcpy(&count, payload.data(), sizeof(count));
				if (count > 256 || payload.size() != sizeof(count) + count * 3)
				{
					Logging::Log("IpcServer: invalid LED color payload.");
					break;
				}
				std::lock_guard<std::mutex> lock(g_stateMutex);
				g_ledColors = {};
				for (size_t i = 0; i < count; ++i)
					std::memcpy(g_ledColors[i].data(), payload.data() + sizeof(count) + i * 3, 3);
				g_ledUpdated = std::chrono::steady_clock::now();
			}
			break;
		case IpcServer::MessageType::SetMotionTelemetry:
			if (payload.size() == sizeof(IpcServer::SetMotionTelemetryPayload))
			{
				IpcServer::SetMotionTelemetryPayload msg;
				std::memcpy(&msg, payload.data(), sizeof(msg));
				if (std::isfinite(msg.heaveG))
				{
					std::lock_guard<std::mutex> lock(g_motionMutex);
					g_motionTelemetry.heaveG = std::clamp(msg.heaveG, -3.0f, 3.0f);
					g_motionUpdated = std::chrono::steady_clock::now();
				}
			}
			else Logging::Log("IpcServer: invalid motion telemetry payload size.");
			break;
		case IpcServer::MessageType::RequestFrameTiming:
			if (payload.empty())
			{
				IpcServer::FrameTimingPayload timing{};
				{
					std::lock_guard<std::mutex> lock(g_timingMutex);
					if (std::chrono::steady_clock::now() - g_timingUpdated < std::chrono::seconds(2)) timing = g_frameTiming;
				}
				if (!WriteMessage(IpcServer::MessageType::FrameTiming, &timing, sizeof(timing)))
					Logging::Log("IpcServer: failed to send frame timing response.");
			}
			else Logging::Log("IpcServer: invalid frame timing request.");
			break;
		case IpcServer::MessageType::RequestPerformance:
			if (payload.empty())
			{
				g_performanceRequested.store(GetTickCount64());
				IpcServer::PerformancePayload sample{};
				{
					std::lock_guard<std::mutex> lock(g_timingMutex);
					if (std::chrono::steady_clock::now() - g_performanceUpdated < std::chrono::seconds(2)) sample = g_performance;
				}
				if (!WriteMessage(IpcServer::MessageType::Performance, &sample, sizeof(sample)))
					Logging::Log("IpcServer: failed to send performance response.");
			}
			else Logging::Log("IpcServer: invalid performance request.");
			break;
		case IpcServer::MessageType::SetEditModeActive:
			if (payload.size() >= sizeof(IpcServer::SetEditModeActivePayload))
			{
				IpcServer::SetEditModeActivePayload msg;
				std::memcpy(&msg, payload.data(), sizeof(msg));
				g_editModeActive = msg.active != 0;
				Logging::Log(std::string("IpcServer: edit mode ") + (g_editModeActive ? "enabled." : "disabled."));
			}
			break;
		default:
			break;
		}
	}

	void ServerLoop()
	{
		Logging::Log("IpcServer::ServerLoop: starting, pipe name \\\\.\\pipe\\DonutzVrHudOverlay");
		while (g_running)
		{
			HANDLE pipe = CreateNamedPipeW(
				kPipeName,
				PIPE_ACCESS_DUPLEX,
				PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT,
				1,
				64 * 1024,
				64 * 1024,
				0,
				nullptr);

			if (pipe == INVALID_HANDLE_VALUE)
			{
				Logging::Log("IpcServer::ServerLoop: CreateNamedPipeW failed with GetLastError=" + std::to_string(GetLastError()));
				break;
			}

			Logging::Log("IpcServer::ServerLoop: pipe created, waiting for client connection.");
			const BOOL connected = ConnectNamedPipe(pipe, nullptr) ? TRUE : (GetLastError() == ERROR_PIPE_CONNECTED);
			if (connected)
			{
				Logging::Log("IpcServer::ServerLoop: client connected.");
				{
					std::lock_guard<std::mutex> lock(g_writeMutex);
					g_activeClientPipe = pipe;
				}
				while (g_running)
				{
					BYTE header[5]; // 1 byte type + 4 byte length
					if (!ReadExact(pipe, header, sizeof(header)))
					{
						break;
					}

					const auto type = static_cast<IpcServer::MessageType>(header[0]);
					int32_t length = 0;
					std::memcpy(&length, header + 1, sizeof(length));

					if (length < 0 || length > (16 * 1024 * 1024))
					{
						break;
					}

					std::vector<BYTE> payload(static_cast<size_t>(length));
					if (length > 0 && !ReadExact(pipe, payload.data(), static_cast<DWORD>(length)))
					{
						break;
					}

					HandleMessage(type, payload);
				}
				{
					std::lock_guard<std::mutex> lock(g_writeMutex);
					g_activeClientPipe = INVALID_HANDLE_VALUE;
				}
			}

			DisconnectNamedPipe(pipe);
			CloseHandle(pipe);
		}
	}
}

namespace IpcServer
{
	bool IsPerformanceRequested()
	{
		const auto last = g_performanceRequested.load();
		return last != 0 && GetTickCount64() - last < 2000;
	}

	void PublishPerformance(const PerformancePayload& payload)
	{
		std::unique_lock<std::mutex> lock(g_timingMutex, std::try_to_lock);
		if (!lock.owns_lock()) return;
		g_performance = payload;
		g_performanceUpdated = std::chrono::steady_clock::now();
	}

	void PublishFrameTiming(float submissionIntervalMs, float layerElapsedMs)
	{
		std::unique_lock<std::mutex> lock(g_timingMutex, std::try_to_lock);
		if (!lock.owns_lock()) return;
		g_frameTiming = { submissionIntervalMs, layerElapsedMs };
		g_timingUpdated = std::chrono::steady_clock::now();
	}

	void EnsureStarted()
	{
		bool expected = false;
		if (g_running.compare_exchange_strong(expected, true))
		{
			g_serverThread = std::thread(ServerLoop);
		}
	}

	void Stop()
	{
		if (g_running.exchange(false))
		{
			// Wake up a blocked ConnectNamedPipe/ReadFile by connecting a
			// dummy client, then join.
			HANDLE dummy = CreateFileW(kPipeName, GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, 0, nullptr);
			if (dummy != INVALID_HANDLE_VALUE)
			{
				CloseHandle(dummy);
			}

			if (g_serverThread.joinable())
			{
				g_serverThread.join();
			}
		}
	}

	void DetachForProcessExit()
	{
		// At DLL_PROCESS_DETACH the process is unwinding; other threads may
		// already have been terminated by the OS, and calling into
		// synchronization primitives/joining here can deadlock. Just flag
		// the loop to stop (best-effort) and detach so the std::thread
		// destructor (which runs at static/global teardown) doesn't call
		// std::terminate() for a still-joinable thread -- that call to
		// std::terminate() is what surfaces as "abort() has been called"
		// when the host application (iRacing) shuts down with this layer
		// loaded.
		g_running = false;
		if (g_serverThread.joinable())
		{
			g_serverThread.detach();
		}
	}

	std::vector<PanelState> GetPanelsSnapshot()
	{
		std::lock_guard<std::mutex> lock(g_stateMutex);
		std::vector<PanelState> result;
		result.reserve(g_panels.size());
		const auto now = std::chrono::steady_clock::now();
		for (const auto& [key, panel] : g_panels)
		{
			const auto heartbeat = g_transientPanelHeartbeats.find(key);
			if (heartbeat != g_transientPanelHeartbeats.end() && now - heartbeat->second > std::chrono::seconds(1))
				continue;
			result.push_back(panel);
		}
		return result;
	}

	bool ConsumeRecenterRequested()
	{
		return g_recenterRequested.exchange(false);
	}

	bool IsEditModeActive()
	{
		return g_editModeActive.load();
	}

	void ApplyControllerTransform(
		const PanelIdBytes& panelId,
		float positionX, float positionY, float positionZ,
		float rotationDegX, float rotationDegY, float rotationDegZ)
	{
		std::lock_guard<std::mutex> lock(g_stateMutex);
		auto it = g_panels.find(ToKey(panelId));
		if (it == g_panels.end())
		{
			return;
		}
		it->second.positionX = positionX;
		it->second.positionY = positionY;
		it->second.positionZ = positionZ;
		it->second.rotationDegX = rotationDegX;
		it->second.rotationDegY = rotationDegY;
		it->second.rotationDegZ = rotationDegZ;
	}

	LedColors GetLedColors()
	{
		std::lock_guard<std::mutex> lock(g_stateMutex);
		if (std::chrono::steady_clock::now() - g_ledUpdated > std::chrono::seconds(2)) return {};
		return g_ledColors;
	}

	MotionTelemetry GetMotionTelemetry()
	{
		std::lock_guard<std::mutex> lock(g_motionMutex);
		if (std::chrono::steady_clock::now() - g_motionUpdated > std::chrono::milliseconds(500)) return {};
		return g_motionTelemetry;
	}

	void QueuePanelTransformUpdated(const PanelState& panel)
	{
		PanelTransformUpdatedPayload payload{};
		payload.panelId = panel.panelId;
		payload.positionX = panel.positionX;
		payload.positionY = panel.positionY;
		payload.positionZ = panel.positionZ;
		payload.rotationDegX = panel.rotationDegX;
		payload.rotationDegY = panel.rotationDegY;
		payload.rotationDegZ = panel.rotationDegZ;
		WriteMessage(MessageType::PanelTransformUpdated, &payload, sizeof(payload));
	}

	void QueueControllerNudgeAction(uint8_t nudgeAction)
	{
		ControllerNudgeActionPayload payload{};
		payload.nudgeAction = nudgeAction;
		WriteMessage(MessageType::ControllerNudgeAction, &payload, sizeof(payload));
	}

	void QueueControllerGrabStarted(const PanelIdBytes& panelId)
	{
		ControllerGrabStartedPayload payload{};
		payload.panelId = panelId;
		WriteMessage(MessageType::ControllerGrabStarted, &payload, sizeof(payload));
	}
}

extern "C" BOOL APIENTRY DllMain(HMODULE /*module*/, DWORD reason, LPVOID /*reserved*/)
{
	if (reason == DLL_PROCESS_DETACH)
	{
		// The host application (e.g. iRacing.exe) is exiting. If the IPC
		// server's std::thread is still joinable when its destructor runs
		// during static/global object teardown, the C++ runtime calls
		// std::terminate(), which aborts the process -- visible to the
		// user as a "Debug Error! ... abort() has been called" dialog on
		// exit. Detach it here instead so no code assumes it's still safe
		// to join a thread this late in process teardown.
		IpcServer::DetachForProcessExit();
	}
	return TRUE;
}
