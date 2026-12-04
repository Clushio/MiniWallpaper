#include "Playback.h"

#include <d3d10_1.h>
#include <d3d11.h>
#include <d3dcompiler.h>
#include <dxgi1_2.h>
#include <mfapi.h>
#include <mferror.h>
#include <mfmediaengine.h>
#include <wrl/client.h>

#include <algorithm>
#include <atomic>
#include <cmath>
#include <memory>
#include <new>

using Microsoft::WRL::ComPtr;

namespace
{
constexpr char FrameShader[] = R"(
struct Vertex
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
};

Vertex FrameVertex(uint index : SV_VertexID)
{
    Vertex vertex;
    vertex.uv = float2((index << 1) & 2, index & 2);
    vertex.position = float4(vertex.uv.x * 2 - 1, 1 - vertex.uv.y * 2, 0, 1);
    return vertex;
}

Texture2D videoFrame : register(t0);
SamplerState linearSampler : register(s0);
cbuffer FrameLayout : register(b0)
{
    float4 textureRect;
};

float4 FramePixel(Vertex vertex) : SV_Target
{
    return videoFrame.Sample(linearSampler, textureRect.xy + vertex.uv * textureRect.zw);
}
)";

class MediaNotifications final : public IMFMediaEngineNotify
{
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** result) override
    {
        if (!result)
            return E_POINTER;
        *result = nullptr;
        if (iid != __uuidof(IUnknown) && iid != __uuidof(IMFMediaEngineNotify))
            return E_NOINTERFACE;

        *result = static_cast<IMFMediaEngineNotify*>(this);
        AddRef();
        return S_OK;
    }

    ULONG STDMETHODCALLTYPE AddRef() override
    {
        return ++references_;
    }

    ULONG STDMETHODCALLTYPE Release() override
    {
        const ULONG remaining = --references_;
        if (remaining == 0)
            delete this;
        return remaining;
    }

    HRESULT STDMETHODCALLTYPE EventNotify(DWORD event, DWORD_PTR parameter1, DWORD parameter2) override
    {
        if (event == MF_MEDIA_ENGINE_EVENT_NOTIFYSTABLESTATE)
            SetEvent(reinterpret_cast<HANDLE>(parameter1));
        if (event == MF_MEDIA_ENGINE_EVENT_ERROR)
        {
            const auto detail = static_cast<HRESULT>(parameter2);
            failure.store(FAILED(detail) ? detail : MF_E_INVALID_FILE_FORMAT);
        }
        return S_OK;
    }

    std::atomic<HRESULT> failure{ S_OK };

private:
    std::atomic<ULONG> references_{ 1 };
};

void LimitDesktopSize(UINT& width, UINT& height) noexcept
{
    const bool portrait = height > width;
    const auto widthLimit = portrait ? 1080u : 1920u;
    const auto heightLimit = portrait ? 1920u : 1080u;
    if (width <= widthLimit && height <= heightLimit)
        return;

    const double scale = std::min(static_cast<double>(widthLimit) / width,
        static_cast<double>(heightLimit) / height);
    width = static_cast<UINT>(std::max(1L, std::lround(width * scale)));
    height = static_cast<UINT>(std::max(1L, std::lround(height * scale)));
}

RECT FitRect(UINT width, UINT height, DWORD videoWidth, DWORD videoHeight) noexcept
{
    if (!videoWidth || !videoHeight)
        return { 0, 0, static_cast<LONG>(width), static_cast<LONG>(height) };

    const double factor = std::min(static_cast<double>(width) / videoWidth,
        static_cast<double>(height) / videoHeight);
    const auto fittedWidth = static_cast<LONG>(std::lround(videoWidth * factor));
    const auto fittedHeight = static_cast<LONG>(std::lround(videoHeight * factor));
    const LONG left = (static_cast<LONG>(width) - fittedWidth) / 2;
    const LONG top = (static_cast<LONG>(height) - fittedHeight) / 2;
    return { left, top, left + fittedWidth, top + fittedHeight };
}
}

struct Player final
{
    explicit Player(HWND target) noexcept : target_(target) {}

    ~Player()
    {
        if (engine_)
            engine_->Shutdown();
        engine_.Reset();
        notifications_.Reset();
        renderTarget_.Reset();
        swapChain_.Reset();
        frameView_.Reset();
        frameTexture_.Reset();
        layoutBuffer_.Reset();
        sampler_.Reset();
        pixelShader_.Reset();
        vertexShader_.Reset();
        context_.Reset();
        dxgiManager_.Reset();
        device_.Reset();
        if (foundationStarted_)
            MFShutdown();
    }

    HRESULT Open(PCWSTR path) noexcept;
    HRESULT Play() noexcept;
    HRESULT Pause() noexcept;
    HRESULT Configure(int volume, ScaleMode scale) noexcept;
    HRESULT Update(PlaybackState* state) noexcept;
    void SetDesktopLimit(bool enabled) noexcept;
    RenderingStats Stats() const noexcept;

private:
    HRESULT CreateGraphics() noexcept;
    HRESULT CreateFrameRenderer() noexcept;
    HRESULT PrepareSurface(UINT width, UINT height) noexcept;
    HRESULT CacheFrame(UINT width, UINT height) noexcept;
    HRESULT PresentFrame(UINT width, UINT height) noexcept;
    HRESULT DrawFrame(UINT width, UINT height) noexcept;

    HWND target_;
    bool foundationStarted_ = false;
    bool playRequested_ = true;
    bool replayRequested_ = false;
    bool layoutChanged_ = false;
    bool limitDesktop_ = false;
    bool usesWarp_ = false;
    UINT64 presentedFrames_ = 0;
    ScaleMode scale_ = ScaleMode::Fit;
    UINT width_ = 0;
    UINT height_ = 0;
    UINT frameWidth_ = 0;
    UINT frameHeight_ = 0;
    DWORD videoWidth_ = 0;
    DWORD videoHeight_ = 0;
    ComPtr<ID3D11Device> device_;
    ComPtr<ID3D11DeviceContext> context_;
    ComPtr<IMFDXGIDeviceManager> dxgiManager_;
    ComPtr<IDXGISwapChain1> swapChain_;
    ComPtr<ID3D11RenderTargetView> renderTarget_;
    ComPtr<ID3D11Texture2D> frameTexture_;
    ComPtr<ID3D11ShaderResourceView> frameView_;
    ComPtr<ID3D11VertexShader> vertexShader_;
    ComPtr<ID3D11PixelShader> pixelShader_;
    ComPtr<ID3D11SamplerState> sampler_;
    ComPtr<ID3D11Buffer> layoutBuffer_;
    ComPtr<MediaNotifications> notifications_;
    ComPtr<IMFMediaEngine> engine_;
};

HRESULT Player::CreateGraphics() noexcept
{
    constexpr UINT flags = D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_VIDEO_SUPPORT;
    HRESULT result = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, flags, nullptr, 0,
        D3D11_SDK_VERSION, device_.GetAddressOf(), nullptr, nullptr);
    if (FAILED(result))
    {
        result = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_WARP, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nullptr, 0, D3D11_SDK_VERSION, device_.ReleaseAndGetAddressOf(), nullptr, nullptr);
        usesWarp_ = SUCCEEDED(result);
    }
    if (FAILED(result))
        return result;

    ComPtr<ID3D10Multithread> multithread;
    if (SUCCEEDED(device_.As(&multithread)))
        multithread->SetMultithreadProtected(TRUE);

    UINT token = 0;
    result = MFCreateDXGIDeviceManager(&token, dxgiManager_.GetAddressOf());
    if (FAILED(result))
        return result;
    result = dxgiManager_->ResetDevice(device_.Get(), token);
    return FAILED(result) ? result : CreateFrameRenderer();
}

HRESULT Player::CreateFrameRenderer() noexcept
{
    device_->GetImmediateContext(context_.GetAddressOf());

    ComPtr<ID3DBlob> vertexCode;
    auto result = D3DCompile(FrameShader, sizeof(FrameShader) - 1, nullptr, nullptr, nullptr,
        "FrameVertex", "vs_4_0", 0, 0, vertexCode.GetAddressOf(), nullptr);
    if (FAILED(result))
        return result;
    result = device_->CreateVertexShader(vertexCode->GetBufferPointer(), vertexCode->GetBufferSize(),
        nullptr, vertexShader_.GetAddressOf());
    if (FAILED(result))
        return result;

    ComPtr<ID3DBlob> pixelCode;
    result = D3DCompile(FrameShader, sizeof(FrameShader) - 1, nullptr, nullptr, nullptr,
        "FramePixel", "ps_4_0", 0, 0, pixelCode.GetAddressOf(), nullptr);
    if (FAILED(result))
        return result;
    result = device_->CreatePixelShader(pixelCode->GetBufferPointer(), pixelCode->GetBufferSize(),
        nullptr, pixelShader_.GetAddressOf());
    if (FAILED(result))
        return result;

    D3D11_SAMPLER_DESC sampling{};
    sampling.Filter = D3D11_FILTER_MIN_MAG_MIP_LINEAR;
    sampling.AddressU = D3D11_TEXTURE_ADDRESS_CLAMP;
    sampling.AddressV = D3D11_TEXTURE_ADDRESS_CLAMP;
    sampling.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
    sampling.ComparisonFunc = D3D11_COMPARISON_NEVER;
    sampling.MaxLOD = D3D11_FLOAT32_MAX;
    sampling.MaxAnisotropy = 1;
    result = device_->CreateSamplerState(&sampling, sampler_.GetAddressOf());
    if (FAILED(result))
        return result;

    D3D11_BUFFER_DESC layout{};
    layout.ByteWidth = 4 * sizeof(float);
    layout.BindFlags = D3D11_BIND_CONSTANT_BUFFER;
    return device_->CreateBuffer(&layout, nullptr, layoutBuffer_.GetAddressOf());
}

HRESULT Player::Open(PCWSTR path) noexcept
{
    HRESULT result = MFStartup(MF_VERSION, MFSTARTUP_NOSOCKET);
    if (FAILED(result))
        return result;
    foundationStarted_ = true;

    result = CreateGraphics();
    if (FAILED(result))
        return result;

    notifications_.Attach(new (std::nothrow) MediaNotifications());
    if (!notifications_)
        return E_OUTOFMEMORY;
    ComPtr<IMFAttributes> attributes;
    result = MFCreateAttributes(attributes.GetAddressOf(), 3);
    if (FAILED(result))
        return result;
    result = attributes->SetUnknown(MF_MEDIA_ENGINE_CALLBACK, notifications_.Get());
    if (FAILED(result))
        return result;
    result = attributes->SetUnknown(MF_MEDIA_ENGINE_DXGI_MANAGER, dxgiManager_.Get());
    if (FAILED(result))
        return result;
    result = attributes->SetUINT32(MF_MEDIA_ENGINE_VIDEO_OUTPUT_FORMAT, DXGI_FORMAT_B8G8R8A8_UNORM);
    if (FAILED(result))
        return result;

    ComPtr<IMFMediaEngineClassFactory> factory;
    result = CoCreateInstance(CLSID_MFMediaEngineClassFactory, nullptr, CLSCTX_INPROC_SERVER,
        IID_PPV_ARGS(factory.GetAddressOf()));
    if (FAILED(result))
        return result;

    result = factory->CreateInstance(0, attributes.Get(), engine_.GetAddressOf());
    if (FAILED(result))
        return result;
    result = engine_->SetMuted(TRUE);
    if (FAILED(result))
        return result;
    result = engine_->SetLoop(TRUE);
    if (FAILED(result))
        return result;
    result = engine_->SetAutoPlay(TRUE);
    if (FAILED(result))
        return result;

    ComPtr<IMFByteStream> stream;
    result = MFCreateFile(MF_ACCESSMODE_READ, MF_OPENMODE_FAIL_IF_NOT_EXIST, MF_FILEFLAGS_NONE,
        path, stream.GetAddressOf());
    if (FAILED(result))
        return result;

    ComPtr<IMFMediaEngineEx> engineEx;
    result = engine_.As(&engineEx);
    if (FAILED(result))
        return result;

    // The file is supplied as a local byte stream. The name identifies its container.
    BSTR mediaName = SysAllocString(L"preview.mp4");
    if (!mediaName)
        return E_OUTOFMEMORY;
    result = engineEx->SetSourceFromByteStream(stream.Get(), mediaName);
    SysFreeString(mediaName);
    return result;
}

HRESULT Player::PrepareSurface(UINT width, UINT height) noexcept
{
    if (swapChain_)
    {
        renderTarget_.Reset();
        return swapChain_->ResizeBuffers(0, width, height, DXGI_FORMAT_UNKNOWN, 0);
    }

    ComPtr<IDXGIDevice> dxgiDevice;
    auto result = device_.As(&dxgiDevice);
    if (FAILED(result))
        return result;
    ComPtr<IDXGIAdapter> adapter;
    result = dxgiDevice->GetAdapter(adapter.GetAddressOf());
    if (FAILED(result))
        return result;
    ComPtr<IDXGIFactory2> factory;
    result = adapter->GetParent(IID_PPV_ARGS(factory.GetAddressOf()));
    if (FAILED(result))
        return result;

    DXGI_SWAP_CHAIN_DESC1 description{};
    description.Width = width;
    description.Height = height;
    description.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
    description.SampleDesc.Count = 1;
    description.Scaling = DXGI_SCALING_STRETCH;
    description.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    description.BufferCount = 2;
    // The blt model also works with the layered child window used by the desktop host.
    description.SwapEffect = DXGI_SWAP_EFFECT_DISCARD;
    result = factory->CreateSwapChainForHwnd(device_.Get(), target_, &description, nullptr, nullptr,
        swapChain_.GetAddressOf());
    if (FAILED(result))
        return result;
    return factory->MakeWindowAssociation(target_, DXGI_MWA_NO_ALT_ENTER);
}

HRESULT Player::CacheFrame(UINT width, UINT height) noexcept
{
    auto result = engine_->GetNativeVideoSize(&videoWidth_, &videoHeight_);
    if (FAILED(result))
        return result;
    if (!videoWidth_ || !videoHeight_)
        return MF_E_INVALIDMEDIATYPE;
    const auto xScale = static_cast<double>(width) / videoWidth_;
    const auto yScale = static_cast<double>(height) / videoHeight_;
    const auto factor = std::min(1.0, scale_ == ScaleMode::Fill ? std::max(xScale, yScale) : std::min(xScale, yScale));
    const auto frameWidth = static_cast<UINT>(std::max(1L, std::lround(videoWidth_ * factor)));
    const auto frameHeight = static_cast<UINT>(std::max(1L, std::lround(videoHeight_ * factor)));
    if (!frameTexture_ || frameWidth != frameWidth_ || frameHeight != frameHeight_)
    {
        D3D11_TEXTURE2D_DESC description{};
        description.Width = frameWidth;
        description.Height = frameHeight;
        description.MipLevels = 1;
        description.ArraySize = 1;
        description.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        description.SampleDesc.Count = 1;
        description.BindFlags = D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE;
        result = device_->CreateTexture2D(&description, nullptr, frameTexture_.ReleaseAndGetAddressOf());
        if (FAILED(result))
            return result;
        result = device_->CreateShaderResourceView(frameTexture_.Get(), nullptr,
            frameView_.ReleaseAndGetAddressOf());
        if (FAILED(result))
            return result;
        frameWidth_ = frameWidth;
        frameHeight_ = frameHeight;
    }

    const RECT destination{ 0, 0, static_cast<LONG>(frameWidth), static_cast<LONG>(frameHeight) };
    return engine_->TransferVideoFrame(frameTexture_.Get(), nullptr, &destination, nullptr);
}

HRESULT Player::PresentFrame(UINT width, UINT height) noexcept
{
    if (!renderTarget_)
    {
        ComPtr<ID3D11Texture2D> buffer;
        auto result = swapChain_->GetBuffer(0, IID_PPV_ARGS(buffer.GetAddressOf()));
        if (FAILED(result))
            return result;
        result = device_->CreateRenderTargetView(buffer.Get(), nullptr, renderTarget_.GetAddressOf());
        if (FAILED(result))
            return result;
    }

    RECT bounds = FitRect(width, height, videoWidth_, videoHeight_);
    float textureRect[]{ 0.0f, 0.0f, 1.0f, 1.0f };
    if (scale_ == ScaleMode::Fill)
    {
        // Crop the full cached image at presentation time so a paused frame can change modes.
        bounds = { 0, 0, static_cast<LONG>(width), static_cast<LONG>(height) };
        const float sourceAspect = static_cast<float>(videoWidth_) / videoHeight_;
        const float targetAspect = static_cast<float>(width) / height;
        if (sourceAspect > targetAspect)
            textureRect[2] = targetAspect / sourceAspect;
        else
            textureRect[3] = sourceAspect / targetAspect;
        textureRect[0] = (1.0f - textureRect[2]) / 2.0f;
        textureRect[1] = (1.0f - textureRect[3]) / 2.0f;
    }
    if (bounds.right <= bounds.left || bounds.bottom <= bounds.top)
        return S_OK;
    D3D11_VIEWPORT viewport{};
    viewport.TopLeftX = static_cast<float>(bounds.left);
    viewport.TopLeftY = static_cast<float>(bounds.top);
    viewport.Width = static_cast<float>(bounds.right - bounds.left);
    viewport.Height = static_cast<float>(bounds.bottom - bounds.top);
    viewport.MaxDepth = 1.0f;
    if (bounds.left != 0 || bounds.top != 0 || bounds.right != static_cast<LONG>(width)
        || bounds.bottom != static_cast<LONG>(height))
    {
        constexpr FLOAT background[]{ 9.0f / 255.0f, 11.0f / 255.0f, 19.0f / 255.0f, 1.0f };
        context_->ClearRenderTargetView(renderTarget_.Get(), background);
    }
    context_->OMSetRenderTargets(1, renderTarget_.GetAddressOf(), nullptr);
    context_->RSSetViewports(1, &viewport);
    context_->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    context_->VSSetShader(vertexShader_.Get(), nullptr, 0);
    context_->PSSetShader(pixelShader_.Get(), nullptr, 0);
    context_->UpdateSubresource(layoutBuffer_.Get(), 0, nullptr, textureRect, 0, 0);
    context_->PSSetConstantBuffers(0, 1, layoutBuffer_.GetAddressOf());
    context_->PSSetSamplers(0, 1, sampler_.GetAddressOf());
    context_->PSSetShaderResources(0, 1, frameView_.GetAddressOf());
    context_->Draw(3, 0);

    // Release bindings before Media Foundation writes the next frame or DXGI resizes.
    ID3D11ShaderResourceView* unbound = nullptr;
    context_->PSSetShaderResources(0, 1, &unbound);
    context_->OMSetRenderTargets(0, nullptr, nullptr);
    const auto result = swapChain_->Present(0, 0);
    if (result == S_OK)
        ++presentedFrames_;
    return result;
}

HRESULT Player::DrawFrame(UINT width, UINT height) noexcept
{
    const bool resized = !swapChain_ || width != width_ || height != height_;
    LONGLONG timestamp = 0;
    const auto tick = engine_->OnVideoStreamTick(&timestamp);
    if (FAILED(tick))
        return tick;
    if (tick == S_OK)
    {
        const auto result = CacheFrame(width, height);
        if (FAILED(result))
            return result;
    }
    if (!frameView_ || (tick == S_FALSE && !resized && !layoutChanged_))
        return S_OK;

    // The last frame is independent of the swap chain and survives paused resizes.
    if (resized)
    {
        const auto result = PrepareSurface(width, height);
        if (FAILED(result))
            return result;
        width_ = width;
        height_ = height;
    }
    const auto result = PresentFrame(width, height);
    if (SUCCEEDED(result))
        layoutChanged_ = false;
    return result;
}

HRESULT Player::Play() noexcept
{
    const bool restarting = engine_->IsEnded() != FALSE;
    if (restarting)
    {
        const auto result = engine_->SetCurrentTime(0.0);
        if (FAILED(result))
            return result;
    }
    const auto result = engine_->Play();
    if (SUCCEEDED(result))
    {
        playRequested_ = true;
        replayRequested_ = restarting;
    }
    return result;
}

HRESULT Player::Pause() noexcept
{
    const auto result = engine_->Pause();
    if (SUCCEEDED(result))
        playRequested_ = false;
    return result;
}

HRESULT Player::Configure(int volume, ScaleMode scale) noexcept
{
    if (volume < 0 || volume > 100 || (scale != ScaleMode::Fit && scale != ScaleMode::Fill))
        return E_INVALIDARG;

    auto result = engine_->SetVolume(static_cast<double>(volume) / 100.0);
    if (FAILED(result))
        return result;
    result = engine_->SetMuted(volume == 0);
    if (FAILED(result))
        return result;

    layoutChanged_ = layoutChanged_ || scale_ != scale;
    scale_ = scale;
    return S_OK;
}

void Player::SetDesktopLimit(bool enabled) noexcept
{
    limitDesktop_ = enabled;
}

RenderingStats Player::Stats() const noexcept
{
    return { presentedFrames_, videoWidth_, videoHeight_, width_, height_, usesWarp_ ? 1u : 0u };
}

HRESULT Player::Update(PlaybackState* state) noexcept
{
    const auto failure = notifications_->failure.load();
    if (FAILED(failure))
        return failure;

    if (engine_->GetReadyState() < MF_MEDIA_ENGINE_READY_HAVE_CURRENT_DATA)
    {
        *state = PlaybackState::Opening;
        return S_OK;
    }
    if (!engine_->HasVideo())
        return MF_E_INVALIDMEDIATYPE;

    if (engine_->IsEnded())
    {
        *state = replayRequested_ ? PlaybackState::Opening : PlaybackState::Ended;
    }
    else
    {
        replayRequested_ = false;
        if (engine_->IsPaused())
            *state = playRequested_ ? PlaybackState::Opening : PlaybackState::Paused;
        else
            *state = PlaybackState::Playing;
    }

    RECT client{};
    if (!GetClientRect(target_, &client))
        return HRESULT_FROM_WIN32(GetLastError());
    if (client.right <= 0 || client.bottom <= 0)
        return S_OK;

    auto width = static_cast<UINT>(client.right);
    auto height = static_cast<UINT>(client.bottom);
    if (limitDesktop_)
        LimitDesktopSize(width, height);
    const auto result = DrawFrame(width, height);
    if (!frameView_ && *state != PlaybackState::Ended)
        *state = PlaybackState::Opening;
    return result;
}

HRESULT WINAPI MW_Open(HWND target, PCWSTR path, Player** player) noexcept
{
    if (!player)
        return E_POINTER;
    *player = nullptr;
    if (!IsWindow(target) || !path || !*path)
        return E_INVALIDARG;

    std::unique_ptr<Player> instance(new (std::nothrow) Player(target));
    if (!instance)
        return E_OUTOFMEMORY;
    const auto result = instance->Open(path);
    if (SUCCEEDED(result))
        *player = instance.release();
    return result;
}

HRESULT WINAPI MW_Play(Player* player) noexcept
{
    return player ? player->Play() : E_POINTER;
}

HRESULT WINAPI MW_Pause(Player* player) noexcept
{
    return player ? player->Pause() : E_POINTER;
}

HRESULT WINAPI MW_Configure(Player* player, int volume, ScaleMode scale) noexcept
{
    return player ? player->Configure(volume, scale) : E_POINTER;
}

HRESULT WINAPI MW_SetDesktopLimit(Player* player, BOOL enabled) noexcept
{
    if (!player)
        return E_POINTER;
    player->SetDesktopLimit(enabled != FALSE);
    return S_OK;
}

HRESULT WINAPI MW_GetRenderingStats(Player* player, RenderingStats* stats) noexcept
{
    if (!player || !stats)
        return E_POINTER;
    *stats = player->Stats();
    return S_OK;
}

HRESULT WINAPI MW_Update(Player* player, PlaybackState* state) noexcept
{
    return player && state ? player->Update(state) : E_POINTER;
}

void WINAPI MW_Close(Player* player) noexcept
{
    delete player;
}
