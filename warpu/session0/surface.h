// SPDX-License-Identifier: MIT
// One-frame smoke test. Never present a swap chain or assume a hardware encoder.
#pragma once
#define COBJMACROS
#include <d3d11.h>
#pragma comment(lib, "d3d11.lib")

/**
 * @brief Round trip an XRGB test frame through an offscreen render target.
 * @param driver Hardware first, software WARP as an explicit control.
 * @param pixels Fixture data valid only during the video callback.
 * @param pitch Fixture bytes per row.
 * @return HRESULT indicating texture creation and byte-for-byte readback status.
 */
static HRESULT test_surface(D3D_DRIVER_TYPE driver, const void *pixels, UINT pitch) {
  ID3D11Device *device = NULL;
  ID3D11DeviceContext *ctx = NULL;
  ID3D11Texture2D *gpu = NULL;
  ID3D11Texture2D *cpu = NULL;
  D3D11_TEXTURE2D_DESC desc = {0};
  D3D11_SUBRESOURCE_DATA data = {pixels, pitch, 0};
  D3D11_MAPPED_SUBRESOURCE mapped = {0};
  HRESULT hr = D3D11CreateDevice(NULL, driver, NULL, 0, NULL, 0, D3D11_SDK_VERSION, &device, NULL, &ctx);
  if (FAILED(hr)) {
    return hr;
  }
  desc.Width = 320;
  desc.Height = 240;
  desc.MipLevels = desc.ArraySize = desc.SampleDesc.Count = 1;
  desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
  desc.BindFlags = D3D11_BIND_RENDER_TARGET;
  hr = ID3D11Device_CreateTexture2D(device, &desc, &data, &gpu);
  if (SUCCEEDED(hr)) {
    desc.BindFlags = 0;
    desc.Usage = D3D11_USAGE_STAGING;
    desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
    hr = ID3D11Device_CreateTexture2D(device, &desc, NULL, &cpu);
  }
  if (SUCCEEDED(hr)) {
    ID3D11DeviceContext_CopyResource(ctx, (ID3D11Resource *) cpu, (ID3D11Resource *) gpu);
    hr = ID3D11DeviceContext_Map(ctx, (ID3D11Resource *) cpu, 0, D3D11_MAP_READ, 0, &mapped);
    if (SUCCEEDED(hr)) {
      for (UINT y = 0; y < desc.Height; ++y) {
        if (memcmp((const BYTE *) pixels + y * pitch, (const BYTE *) mapped.pData + y * mapped.RowPitch, desc.Width * 4)) {
          hr = E_FAIL;
          break;
        }
      }
      ID3D11DeviceContext_Unmap(ctx, (ID3D11Resource *) cpu, 0);
    }
  }
  if (cpu) {
    ID3D11Texture2D_Release(cpu);
  }
  if (gpu) {
    ID3D11Texture2D_Release(gpu);
  }
  ID3D11DeviceContext_Release(ctx);
  ID3D11Device_Release(device);
  return hr;
}
