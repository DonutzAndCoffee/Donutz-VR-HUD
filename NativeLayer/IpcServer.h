#pragma once

#include <array>
#include <cstdint>
#include <string>
#include <vector>

// Minimal named-pipe IPC server, hosted inside the target application's
// process (e.g. iRacing.exe) once this layer is loaded. The WPF
// configuration app (Donutz VR HUD.exe) connects to this pipe as a client
// and streams panel transform/visibility updates and frame (D3D11 shared
// texture handle) updates.
//
// Wire format: see ../Shared/OverlayIpcContract.cs for the authoritative,
// shared message layout used by both the native layer and the C# client.
// [MessageType:byte][PayloadLength:int32][Payload bytes], little-endian.
namespace IpcServer
{
	// Must match Shared/OverlayIpcContract.cs's OverlayIpcContractConstants.SharedHandleNameLength.
	constexpr size_t kSharedHandleNameLength = 128;

	// Mirrors Shared/OverlayIpcContract.cs. Layout must stay in sync.
	// Types 1-4 are client->server; types 100+ are server->client (sent
	// over the same duplex pipe once VR controller input produces a panel
	// transform change or a nudge action - see ControllerInput.cpp).
	enum class MessageType : uint8_t
	{
		SetPanelTransform = 1,
		UpdateFrame = 2,
		RemovePanel = 3,
		Recenter = 4,

		// Client -> server: tells the native layer whether the app's edit
		// mode is currently active. VR controller input is only processed
		// by ControllerInput.cpp while this is true (see IsEditModeActive).
		SetEditModeActive = 5,

		// Client -> server: marks a panel as the procedural helmet visor
		// (rendered by VisorRenderer.cpp instead of a textured quad).
		SetVisorParams = 6,

		// Client -> server: optional procedural 3D housing around a panel
		// (rendered by HousingRenderer.cpp).
		SetHousingParams = 7,

		// Client -> server: housing cross-section profile for mesh mode
		// (variable length: SetHousingProfileHeader + points).
		SetHousingProfile = 8,
		SetHousingLeds = 9,
		UpdateLedColors = 10,
		SetMotionTelemetry = 11,
		TransientPanelHeartbeat = 12,
		RequestFrameTiming = 13,
		RequestPerformance = 14,

		// Server -> client.
		PanelTransformUpdated = 100,
		ControllerNudgeAction = 101,
		ControllerGrabStarted = 102,
		FrameTiming = 103,
		Performance = 104,
	};

#pragma pack(push, 1)
	struct PerformancePayload
	{
		float cpuMs = -1;
		float gpuMs = -1;
		float budgetMs = 0;
	};
	static_assert(sizeof(PerformancePayload) == 12, "Performance IPC layout mismatch");

	struct FrameTimingPayload
	{
		float submissionIntervalMs;
		float layerElapsedMs;
	};
	static_assert(sizeof(FrameTimingPayload) == 8, "Frame timing IPC layout mismatch");

	struct PanelIdBytes
	{
		uint8_t bytes[16];
	};

	struct SetPanelTransformPayload
	{
		PanelIdBytes panelId;
		uint8_t enabled;
		float positionX, positionY, positionZ;
		float rotationDegX, rotationDegY, rotationDegZ;
		float widthMeters;
		float heightMeters;
		// Mirrors Shared/OverlayIpcContract.cs's SetPanelTransformMessage.
		// HeadLocked: true = follow the headset (VIEW space) instead of
		// staying fixed relative to the driver's cockpit anchor (LOCAL
		// space, the default).
		uint8_t headLocked;
		// OpaqueBackground: true = composite the quad fully opaque (ignore
		// alpha), so transparent source pixels render as solid black
		// instead of blending with the scene behind the panel.
		uint8_t opaqueBackground;
		// NonInteractive: true = helper visual (edit-mode HUD/highlight
		// frame), excluded from controller laser hit-tests.
		uint8_t nonInteractive;
	};

	struct UpdateFramePayload
	{
		PanelIdBytes panelId;
		int32_t width;
		int32_t height;
		// Null-terminated UTF-16 name passed to
		// IDXGIResource1::CreateSharedHandle by the sender; opened here via
		// ID3D11Device1::OpenSharedResourceByName. A raw handle value would
		// only be valid within the sender's (WPF app's) process, so a named
		// handle is required to cross process boundaries into the host
		// application (e.g. iRacing.exe).
		wchar_t sharedHandleName[kSharedHandleNameLength];
	};

	struct RemovePanelPayload
	{
		PanelIdBytes panelId;
	};

	struct SetEditModeActivePayload
	{
		uint8_t active;
	};

	// Mirrors Shared/OverlayIpcContract.cs's SetVisorParamsMessage.
	struct VisorParams
	{
		float sunR, sunG, sunB, sunOpacity;
		float tintR, tintG, tintB, tintOpacity;
		float stripHeight;
		float stripCurve;
		float scratches;
		float dirt;
		float bubbles;
		uint32_t seed;
		// Shell center offset from the head (meters, head frame) and size multiplier.
		float offsetX, offsetY, offsetZ;
		float size;
		// Sun strip lettering (e.g. car brand), seen mirrored from the inside.
		float textR, textG, textB, textOpacity;
		float textSize;
		float textBlur;
		wchar_t text[64];
		wchar_t fontName[32];
		uint8_t bold;
		uint8_t italic;
		// Hinge angle (degrees) of the fully opened visor.
		float openAngleDeg;
		// How much the lower edge rises towards the side pivots (0 = straight, ~1.5 = strong).
		float edgeCurve;
	};

	struct SetVisorParamsPayload
	{
		PanelIdBytes panelId;
		VisorParams params;
	};

	// Mirrors Shared/OverlayIpcContract.cs's SetHousingParamsMessage
	// (without the panel id / enabled flag). Colors are 0..1 sRGB.
	struct HousingParams
	{
		uint8_t style;
		float bezelWidthMm;
		float depthMm;
		float displayRecessMm;
		float colorR, colorG, colorB;
		float roughness;
		float metallic;
		// Outer corner radius of the housing.
		float cornerRadiusMm;
		float bezelTopMm = 12.0f;
		float bezelBottomMm = 12.0f;
		float bezelLeftMm = 12.0f;
		float bezelRightMm = 12.0f;
		uint8_t logoPosition = 0;
		float logoWidthMm = 40.0f;
		wchar_t logoPath[512]{};
		// 0 = fallback quads, 1 = stable mesh, 2 = head-facing stereo quads, 3 = true stereo projection,
		// 4 = display-plane stereo quads (recommended), 5 = experimental (4 plus depth check marker).
		uint8_t renderMode;
		// Housing resolution scale; mode 2 also scales the dashboard (0.5..1).
		float renderScale;
		uint8_t motionEnabled;
		float motionStrength;
	};

	// One cross-section point: inset from the outer edge (mm) and depth as
	// percent of the housing depth (0 = front, -100 = back).
	struct HousingProfilePoint
	{
		float insetMm;
		float zPercent;
	};

	struct SetHousingProfileHeader
	{
		PanelIdBytes panelId;
		float frontCornerRadiusMm;
		float backCornerRadiusMm;
		uint8_t cornerSegments;
		uint8_t pointCount;
	};

	struct SetHousingParamsPayload
	{
		PanelIdBytes panelId;
		uint8_t enabled;
		HousingParams params;
	};
	static_assert(sizeof(SetHousingParamsPayload) == 1109, "Housing params IPC layout mismatch");

	struct SetMotionTelemetryPayload
	{
		float heaveG;
	};

	struct HousingLedEdge
	{
		uint8_t enabled;
		uint8_t count;
		uint16_t firstIndex;
		uint8_t reverse;
	};

	enum class HousingLedShape : uint8_t
	{
		Round,
		Rectangular,
		Square
	};

	// Edge order: top, bottom, left, right.
	struct HousingLeds
	{
		HousingLedEdge edges[4];
		float brightness;
		float width;
		HousingLedShape shape;
		float size = 1.0f;
	};

	struct SetHousingLedsPayload
	{
		PanelIdBytes panelId;
		HousingLeds params;
	};
	static_assert(sizeof(SetHousingLedsPayload) == 49, "LED IPC layout mismatch");

	// Server -> client: final transform after a VR controller grab ends
	// (see ControllerInput.cpp), so the managed app can update its
	// OverlayPanel model and persist the new position/rotation.
	struct PanelTransformUpdatedPayload
	{
		PanelIdBytes panelId;
		float positionX, positionY, positionZ;
		float rotationDegX, rotationDegY, rotationDegZ;
	};

	// Server -> client: a VR controller thumbstick nudge was detected;
	// value mirrors Input/PanelNudgeController.cs's NudgeAction enum
	// ordering (see Shared/OverlayIpcContract.cs).
	struct ControllerNudgeActionPayload
	{
		uint8_t nudgeAction;
	};

	// Server -> client: a VR controller just grabbed a panel (trigger
	// pressed while pointing at it). Used by the managed app to
	// auto-activate edit mode so the panel highlight/HUD is visible and
	// the app doesn't appear to "hang" while the user is moving a panel
	// in the headset without having manually toggled edit mode first.
	struct ControllerGrabStartedPayload
	{
		PanelIdBytes panelId;
	};
#pragma pack(pop)

	// Decoded housing profile (mesh mode). revision changes on every
	// update so cached meshes can be rebuilt.
	struct HousingProfile
	{
		float frontCornerRadiusMm = 0.0f;
		float backCornerRadiusMm = 0.0f;
		uint32_t cornerSegments = 8;
		std::vector<HousingProfilePoint> points;
		uint32_t revision = 0;
	};

	// In-memory representation of a single overlay panel, updated by the
	// pipe server as messages arrive and consumed by
	// HookedFunctions::Hook_xrEndFrame to build XrCompositionLayerQuad
	// entries.
	struct PanelState
	{
		PanelIdBytes panelId{};
		bool enabled = false;
		float positionX = 0, positionY = 0, positionZ = -1.0f;
		float rotationDegX = 0, rotationDegY = 0, rotationDegZ = 0;
		float widthMeters = 0.4f;
		float heightMeters = 0.3f;
		bool headLocked = false;
		bool nonInteractive = false;
		bool opaqueBackground = false;
		std::wstring sharedHandleName;
		int32_t frameWidth = 0;
		int32_t frameHeight = 0;
		bool hasFrame = false;
		// Incremented for every UpdateFrame message, i.e. each time the
		// source wrote new content into the shared texture. xrEndFrame only
		// copies the texture into its swapchain when this has changed.
		uint64_t frameSequence = 0;
		// Set via SetVisorParams: panel is rendered as the procedural
		// helmet visor (VisorRenderer.cpp) instead of a quad.
		bool isVisor = false;
		VisorParams visor{};
		// Set via SetHousingParams: draw a procedural 3D housing around
		// the panel's quad (HousingRenderer.cpp).
		bool hasHousing = false;
		HousingParams housing{};
		HousingProfile housingProfile{};
		HousingLeds housingLeds{};
	};

	using LedColors = std::array<std::array<uint8_t, 3>, 256>;
	LedColors GetLedColors();

	struct MotionTelemetry
	{
		float heaveG = 0.0f;
	};
	MotionTelemetry GetMotionTelemetry();

	// Starts the background pipe-server thread on first call; subsequent
	// calls are no-ops. Safe to call from any thread.
	void EnsureStarted();

	// Stops the server and releases the pipe handle. Called from the
	// layer's instance/session teardown path.
	void Stop();

	// Called from DllMain(DLL_PROCESS_DETACH). The process is already
	// tearing down at that point, so this must not block (joining the
	// server thread there risks deadlocking on the loader lock); it just
	// detaches the thread so its std::thread destructor doesn't call
	// std::terminate()/abort() for a still-joinable thread.
	void DetachForProcessExit();

	// Best-effort publish; never waits on the IPC thread from the render thread.
	void PublishFrameTiming(float submissionIntervalMs, float layerElapsedMs);
	void PublishPerformance(const PerformancePayload& payload);
	bool IsPerformanceRequested();

	// Returns a snapshot copy of all currently known panels (thread-safe).
	// Used by HookedFunctions.cpp once per frame.
	std::vector<PanelState> GetPanelsSnapshot();

	// Returns true and clears the flag if a Recenter message was received
	// since the last call (thread-safe, consumed once).
	bool ConsumeRecenterRequested();

	// Returns whether the managed app's edit mode is currently active (set
	// via SetEditModeActive messages). ControllerInput.cpp gates all VR
	// controller grab/nudge processing on this so the controllers stay
	// inert unless the user has explicitly enabled Edit Mode in the GUI.
	bool IsEditModeActive();

	// Called every frame from ControllerInput.cpp while a panel is being
	// held by a VR controller grab, to update its transform in-place so
	// Hook_xrEndFrame reflects the change immediately (thread-safe).
	void ApplyControllerTransform(
		const PanelIdBytes& panelId,
		float positionX, float positionY, float positionZ,
		float rotationDegX, float rotationDegY, float rotationDegZ);

	// Queues a PanelTransformUpdated message to be sent to the connected
	// client on the pipe's write side (e.g. once a VR controller grab
	// ends), so the managed app can persist the final transform. No-op if
	// no client is connected. Thread-safe.
	void QueuePanelTransformUpdated(const PanelState& panel);

	// Queues a ControllerNudgeAction message (value mirrors
	// Input/PanelNudgeController.cs's NudgeAction enum) to be sent to the
	// connected client, e.g. from a VR controller thumbstick nudge.
	// Thread-safe.
	void QueueControllerNudgeAction(uint8_t nudgeAction);

	// Queues a ControllerGrabStarted message (see
	// ControllerGrabStartedPayload) to be sent to the connected client,
	// e.g. once a VR controller grab attaches to a panel. Thread-safe.
	void QueueControllerGrabStarted(const PanelIdBytes& panelId);
}
