#include "FrameMetrics.h"
#include "Logging.h"
#include <cmath>

namespace FrameMetrics
{
	void Collector::Reset()
	{
		std::lock_guard lock(mutex_);
		queries_ = {};
		active_ = -1;
		next_ = 0;
		nextSequence_ = lastGpuSequence_ = 0;
		initialized_ = queryFailed_ = inFrame_ = cpuStarted_ = cpuInvalid_ = false;
		cpuUpdated_ = gpuUpdated_ = {};
		cpuMs_ = gpuMs_ = -1;
		budgetMs_ = 0;
	}

	bool Collector::CreateQueries(ID3D11Device* device)
	{
		if (initialized_) return true;
		if (!device || queryFailed_) return false;
		for (auto& slot : queries_)
		{
			D3D11_QUERY_DESC desc{ D3D11_QUERY_TIMESTAMP_DISJOINT, 0 };
			HRESULT hr = device->CreateQuery(&desc, &slot.disjoint);
			desc.Query = D3D11_QUERY_TIMESTAMP;
			if (SUCCEEDED(hr)) hr = device->CreateQuery(&desc, &slot.start);
			if (SUCCEEDED(hr)) hr = device->CreateQuery(&desc, &slot.end);
			if (FAILED(hr))
			{
				queries_ = {};
				queryFailed_ = true;
				Logging::Log("FrameMetrics: unable to create D3D11 timing queries, HRESULT=" + std::to_string(hr));
				return false;
			}
		}
		initialized_ = true;
		return true;
	}

	void Collector::BeforeWait()
	{
		std::lock_guard lock(mutex_);
		const auto now = Clock::now();
		if (cpuStarted_ && !cpuInvalid_ && !inFrame_)
		{
			const float ms = std::chrono::duration<float, std::milli>(now - cpuStart_).count();
			if (ms >= 0 && ms < 2000) { cpuMs_ = ms; cpuUpdated_ = now; }
		}
		else { cpuMs_ = -1; cpuUpdated_ = {}; }
		cpuStarted_ = false;
		cpuInvalid_ = false;
	}

	void Collector::AfterWait(bool success, bool shouldRender, double periodMs)
	{
		std::lock_guard lock(mutex_);
		if (!success || !shouldRender || !std::isfinite(periodMs) || periodMs <= 0 || periodMs > 1000)
		{
			cpuStarted_ = false;
			cpuUpdated_ = gpuUpdated_ = {};
			for (auto& q : queries_) q.valid = false;
			budgetMs_ = 0;
			return;
		}
		if (budgetMs_ > 0 && std::abs(periodMs - budgetMs_) > budgetMs_ * 0.01)
		{
			cpuUpdated_ = gpuUpdated_ = {};
			for (auto& q : queries_) q.valid = false;
		}
		budgetMs_ = static_cast<float>(periodMs);
		cpuStart_ = Clock::now();
		cpuStarted_ = true;
		cpuInvalid_ = inFrame_;
		if (cpuInvalid_) cpuUpdated_ = {};
	}

	void Collector::Begin(ID3D11Device* device, ID3D11DeviceContext* context)
	{
		std::lock_guard lock(mutex_);
		if (inFrame_)
		{
			cpuInvalid_ = true;
			cpuUpdated_ = {};
			gpuUpdated_ = {};
			if (active_ >= 0 && context)
			{
				auto& previous = queries_[active_];
				context->End(previous.end.Get());
				context->End(previous.disjoint.Get());
				previous.pending = true;
				previous.valid = false;
				active_ = -1;
			}
		}
		inFrame_ = true;
		if (!device || !context || budgetMs_ <= 0 || !CreateQueries(device)) return;
		const auto now = Clock::now();
		for (auto& q : queries_)
		{
			if (!q.pending) continue;
			D3D11_QUERY_DATA_TIMESTAMP_DISJOINT dis{};
			UINT64 a = 0, b = 0;
			const auto flags = D3D11_ASYNC_GETDATA_DONOTFLUSH;
			HRESULT d = context->GetData(q.disjoint.Get(), &dis, sizeof(dis), flags);
			HRESULT s = context->GetData(q.start.Get(), &a, sizeof(a), flags);
			HRESULT e = context->GetData(q.end.Get(), &b, sizeof(b), flags);
			if ((d == S_OK && s == S_OK && e == S_OK) || FAILED(d) || FAILED(s) || FAILED(e))
			{
				if (q.valid && q.sequence > lastGpuSequence_)
				{
					lastGpuSequence_ = q.sequence;
					if (d == S_OK && s == S_OK && e == S_OK && !dis.Disjoint && dis.Frequency && b >= a && now - q.ended < std::chrono::seconds(2))
					{
						gpuMs_ = static_cast<float>(1000.0 * static_cast<double>(b - a) / dis.Frequency);
						gpuUpdated_ = q.ended;
					}
					else gpuUpdated_ = {};
				}
				q.pending = false;
			}
		}
		for (size_t i = 0; i < queries_.size(); ++i)
		{
			size_t index = (next_ + i) % queries_.size();
			auto& q = queries_[index];
			if (q.pending) continue;
			context->Begin(q.disjoint.Get());
			context->End(q.start.Get());
			q.valid = true;
			q.sequence = ++nextSequence_;
			active_ = static_cast<int>(index);
			next_ = (index + 1) % queries_.size();
			break;
		}
	}

	IpcServer::PerformancePayload Collector::End(ID3D11DeviceContext* context)
	{
		std::lock_guard lock(mutex_);
		if (active_ >= 0 && context)
		{
			auto& q = queries_[active_];
			context->End(q.end.Get());
			context->End(q.disjoint.Get());
			q.pending = true;
			q.ended = Clock::now();
		}
		active_ = -1;
		inFrame_ = false;
		const auto now = Clock::now();
		return { cpuUpdated_ != Clock::time_point{} && now - cpuUpdated_ < std::chrono::seconds(2) ? cpuMs_ : -1,
				 gpuUpdated_ != Clock::time_point{} && now - gpuUpdated_ < std::chrono::seconds(2) ? gpuMs_ : -1,
				 budgetMs_ };
	}
}
