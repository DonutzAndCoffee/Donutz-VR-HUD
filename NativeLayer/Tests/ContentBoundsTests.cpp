// Standalone WARP test; compile with ContentBounds.cpp (see README).
#include "..\ContentBounds.h"
#include "..\Logging.h"

#include <d3d11.h>
#include <wrl/client.h>

#include <cmath>
#include <cstdio>
#include <random>
#include <string>
#include <vector>

using Microsoft::WRL::ComPtr;

namespace Logging
{
	bool IsEnabled(LogLevel) { return false; }
	void Log(LogLevel, const std::string&) {}
}

namespace
{
	constexpr int kW = 96, kH = 64;
	ComPtr<ID3D11Device> device;
	ComPtr<ID3D11DeviceContext> context;
	int failures = 0;
	int caseIndex = 0;

	ComPtr<ID3D11Texture2D> MakeTexture(const std::vector<uint32_t>& pixels)
	{
		D3D11_TEXTURE2D_DESC desc{};
		desc.Width = kW;
		desc.Height = kH;
		desc.MipLevels = desc.ArraySize = desc.SampleDesc.Count = 1;
		desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
		desc.BindFlags = D3D11_BIND_SHADER_RESOURCE;
		D3D11_SUBRESOURCE_DATA data{ pixels.data(), kW * 4, 0 };
		ComPtr<ID3D11Texture2D> texture;
		if (FAILED(device->CreateTexture2D(&desc, &data, &texture))) throw 1;
		return texture;
	}

	ContentBounds::Rect Expected(const std::vector<uint32_t>& pixels)
	{
		int minX = kW, minY = kH, maxX = -1, maxY = -1;
		for (int y = 0; y < kH; ++y)
			for (int x = 0; x < kW; ++x)
				if ((pixels[y * kW + x] >> 24) > 16)
				{
					minX = (std::min)(minX, x);
					maxX = (std::max)(maxX, x);
					minY = (std::min)(minY, y);
					maxY = (std::max)(maxY, y);
				}
		ContentBounds::Rect r;
		if (maxX >= minX)
		{
			r.u0 = static_cast<float>(minX) / kW;
			r.v0 = static_cast<float>(minY) / kH;
			r.u1 = static_cast<float>(maxX + 1) / kW;
			r.v1 = static_cast<float>(maxY + 1) / kH;
			r.valid = true;
		}
		return r;
	}

	bool Same(const ContentBounds::Rect& a, const ContentBounds::Rect& b)
	{
		if (a.valid != b.valid) return false;
		return !a.valid || (a.u0 == b.u0 && a.v0 == b.v0 && a.u1 == b.u1 && a.v1 == b.v1);
	}

	void Pump(const std::string& key, ID3D11Texture2D* texture, int frames, bool changed)
	{
		for (int i = 0; i < frames; ++i)
		{
			ContentBounds::Update(key, device.Get(), context.Get(), texture, changed && i == 0);
			context->Flush();
		}
	}

	// The readback is asynchronous: keep presenting frames until the result arrives.
	bool Settles(const std::string& key, ID3D11Texture2D* texture, const ContentBounds::Rect& want, bool changed)
	{
		for (int i = 0; i < 2000; ++i)
		{
			ContentBounds::Update(key, device.Get(), context.Get(), texture, changed && i == 0);
			context->Flush();
			if (i >= 3 && Same(ContentBounds::Get(key), want)) return true;
			if (i > 100) Sleep(1);
		}
		return false;
	}

	void Check(const char* name, const std::vector<uint32_t>& pixels)
	{
		const std::string key = "case" + std::to_string(caseIndex++);
		const auto want = Expected(pixels);
		if (!want.valid)
		{
			// Start from a known non-empty result so an empty one has to be measured.
			const std::vector<uint32_t> full(kW * kH, 0xffffffff);
			const auto fullTexture = MakeTexture(full);
			if (!Settles(key, fullTexture.Get(), Expected(full), true))
			{
				printf("FAIL %s: priming probe did not arrive\n", name);
				++failures;
				return;
			}
		}
		const auto texture = MakeTexture(pixels);
		if (!Settles(key, texture.Get(), want, true))
		{
			const auto got = ContentBounds::Get(key);
			if (failures < 10)
				printf("FAIL %s: got valid=%d [%f %f %f %f], want valid=%d [%f %f %f %f]\n", name, got.valid, got.u0, got.v0,
					got.u1, got.v1, want.valid, want.u0, want.v0, want.u1, want.v1);
			++failures;
		}
	}
}

int main()
{
	if (FAILED(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_WARP, nullptr, 0, nullptr, 0, D3D11_SDK_VERSION, &device, nullptr, &context)))
	{
		printf("FAIL: device\n");
		return 1;
	}
	const uint32_t on = 0xff00ff00, faint = 0x10ffffff, justAbove = 0x11ffffff;
	std::vector<uint32_t> pixels(kW * kH, 0);
	Check("empty", pixels);
	std::fill(pixels.begin(), pixels.end(), faint);
	Check("below threshold", pixels);
	std::fill(pixels.begin(), pixels.end(), on);
	Check("full", pixels);
	for (const auto [x, y] : { std::pair{ 0, 0 }, std::pair{ kW - 1, 0 }, std::pair{ 0, kH - 1 }, std::pair{ kW - 1, kH - 1 }, std::pair{ 40, 30 } })
	{
		std::fill(pixels.begin(), pixels.end(), 0);
		pixels[y * kW + x] = justAbove;
		Check("single pixel", pixels);
	}
	// Left and right extremes on different rows, top and bottom rows with one pixel each.
	std::fill(pixels.begin(), pixels.end(), 0);
	pixels[5 * kW + 50] = on;
	pixels[20 * kW + 3] = on;
	pixels[30 * kW + 90] = on;
	pixels[55 * kW + 40] = on;
	Check("diamond", pixels);
	std::mt19937 rng(1234);
	for (int i = 0; i < 300; ++i)
	{
		std::fill(pixels.begin(), pixels.end(), i % 3 == 0 ? faint : 0);
		const int count = 1 + static_cast<int>(rng() % (i % 2 == 0 ? 4 : 400));
		for (int n = 0; n < count; ++n) pixels[rng() % pixels.size()] = (rng() % 4 == 0) ? justAbove : on;
		Check("random points", pixels);
	}
	for (int i = 0; i < 100; ++i)
	{
		std::fill(pixels.begin(), pixels.end(), 0);
		const int x0 = rng() % kW, x1 = x0 + rng() % (kW - x0), y0 = rng() % kH, y1 = y0 + rng() % (kH - y0);
		for (int y = y0; y <= y1; ++y)
			for (int x = x0; x <= x1; ++x) pixels[y * kW + x] = on;
		Check("random rectangle", pixels);
	}

	// Unchanged content is not probed again; changed content is, also when the change
	// arrives while the probe interval is still running.
	std::fill(pixels.begin(), pixels.end(), 0);
	for (int y = 10; y < 20; ++y)
		for (int x = 10; x < 30; ++x) pixels[y * kW + x] = on;
	const auto first = MakeTexture(pixels);
	const auto firstRect = Expected(pixels);
	if (!Settles("gate", first.Get(), firstRect, true))
	{
		printf("FAIL: first gate probe did not arrive\n");
		++failures;
	}
	std::fill(pixels.begin(), pixels.end(), on);
	const auto second = MakeTexture(pixels);
	Pump("gate", second.Get(), 300, false);
	if (!Same(ContentBounds::Get("gate"), firstRect))
	{
		printf("FAIL: unchanged content was probed again\n");
		++failures;
	}
	if (!Settles("gate", second.Get(), Expected(pixels), true))
	{
		printf("FAIL: changed content was not probed\n");
		++failures;
	}
	Pump("gate", first.Get(), 1, true);
	if (!Settles("gate", first.Get(), firstRect, false))
	{
		printf("FAIL: change during the probe interval was lost\n");
		++failures;
	}

	ContentBounds::Reset();
	printf(failures == 0 ? "PASS: %d content bounds cases\n" : "FAILED (%d cases run)\n", caseIndex);
	return failures == 0 ? 0 : 1;
}
