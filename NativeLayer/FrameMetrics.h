#pragma once

#include <d3d11.h>
#include <wrl/client.h>
#include <array>
#include <chrono>
#include <mutex>
#include "IpcServer.h"

namespace FrameMetrics
{
	class Collector
	{
	public:
		void Reset();
		void BeforeWait();
		void AfterWait(bool success, bool shouldRender, double periodMs);
		void Begin(ID3D11Device* device, ID3D11DeviceContext* context);
		IpcServer::PerformancePayload End(ID3D11DeviceContext* context);

	private:
		using Clock = std::chrono::steady_clock;
		struct Queries
		{
			Microsoft::WRL::ComPtr<ID3D11Query> disjoint, start, end;
			bool pending = false, valid = false;
			uint64_t sequence = 0;
			Clock::time_point ended{};
		};
		std::mutex mutex_;
		std::array<Queries, 4> queries_{};
		int active_ = -1;
		size_t next_ = 0;
		uint64_t nextSequence_ = 0, lastGpuSequence_ = 0;
		bool initialized_ = false, queryFailed_ = false, inFrame_ = false, cpuStarted_ = false, cpuInvalid_ = false;
		Clock::time_point cpuStart_{}, cpuUpdated_{}, gpuUpdated_{};
		float cpuMs_ = -1, gpuMs_ = -1, budgetMs_ = 0;
		bool CreateQueries(ID3D11Device* device);
	};
}
