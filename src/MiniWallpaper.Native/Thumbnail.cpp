#include "Playback.h"

#include <mfapi.h>
#include <mferror.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <wrl/client.h>

#include <algorithm>
#include <cstdint>
#include <cstring>

using Microsoft::WRL::ComPtr;

namespace
{
    struct ThumbnailInfo
    {
        UINT Width;
        UINT Height;
        UINT VideoWidth;
        UINT VideoHeight;
        LONGLONG Duration;
    };

    struct MediaFoundationScope
    {
        ~MediaFoundationScope() { MFShutdown(); }
    };

    struct ComScope
    {
        ~ComScope() { CoUninitialize(); }
    };

    void ResizeFrame(const BYTE* source, LONG stride, UINT width, UINT height,
        BYTE* destination, UINT targetWidth, UINT targetHeight) noexcept
    {
        for (UINT y = 0; y < targetHeight; ++y)
        {
            const auto row = source + static_cast<ptrdiff_t>(y * height / targetHeight) * stride;
            for (UINT x = 0; x < targetWidth; ++x)
            {
                memcpy(destination, row + (x * width / targetWidth) * 4, 4);
                destination += 4;
            }
        }
    }

    HRESULT CopyThumbnail(IMFMediaBuffer* buffer, IMFMediaType* type, BYTE* pixels,
        UINT limit, ThumbnailInfo& info) noexcept
    {
        UINT width = 0;
        UINT height = 0;
        auto result = MFGetAttributeSize(type, MF_MT_FRAME_SIZE, &width, &height);
        if (FAILED(result))
            return result;
        if (width == 0 || height == 0 || width > 16384 || height > 16384)
            return MF_E_INVALIDMEDIATYPE;

        const auto longest = std::max(width, height);
        info.Width = longest <= limit ? width : std::max(1u, width * limit / longest);
        info.Height = longest <= limit ? height : std::max(1u, height * limit / longest);
        info.VideoWidth = width;
        info.VideoHeight = height;

        ComPtr<IMF2DBuffer> surface;
        if (SUCCEEDED(buffer->QueryInterface(IID_PPV_ARGS(surface.GetAddressOf()))))
        {
            BYTE* top = nullptr;
            LONG pitch = 0;
            result = surface->Lock2D(&top, &pitch);
            if (FAILED(result))
                return result;
            ResizeFrame(top, pitch, width, height, pixels, info.Width, info.Height);
            return surface->Unlock2D();
        }

        LONG pitch = 0;
        UINT32 declaredStride = 0;
        if (SUCCEEDED(type->GetUINT32(MF_MT_DEFAULT_STRIDE, &declaredStride)))
            pitch = static_cast<LONG>(declaredStride);
        else if (FAILED(result = MFGetStrideForBitmapInfoHeader(MFVideoFormat_RGB32.Data1, width, &pitch)))
            return result;

        BYTE* bytes = nullptr;
        DWORD length = 0;
        result = buffer->Lock(&bytes, nullptr, &length);
        if (FAILED(result))
            return result;

        const auto rowBytes = pitch < 0 ? -static_cast<int64_t>(pitch) : pitch;
        const auto lastRow = rowBytes * (height - 1);
        if (rowBytes < width * 4 || lastRow + width * 4 > length)
        {
            buffer->Unlock();
            return MF_E_INVALIDMEDIATYPE;
        }

        ResizeFrame(bytes + (pitch < 0 ? lastRow : 0), pitch, width, height, pixels, info.Width, info.Height);
        return buffer->Unlock();
    }

    HRESULT ReadThumbnail(PCWSTR path, BYTE* pixels, UINT limit, ThumbnailInfo& info) noexcept
    {
        auto result = MFStartup(MF_VERSION, MFSTARTUP_NOSOCKET);
        if (FAILED(result))
            return result;
        MediaFoundationScope foundation;

        ComPtr<IMFByteStream> stream;
        result = MFCreateFile(MF_ACCESSMODE_READ, MF_OPENMODE_FAIL_IF_NOT_EXIST, MF_FILEFLAGS_NONE,
            path, stream.GetAddressOf());
        if (FAILED(result))
            return result;

        ComPtr<IMFAttributes> attributes;
        result = MFCreateAttributes(attributes.GetAddressOf(), 1);
        if (FAILED(result))
            return result;
        result = attributes->SetUINT32(MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING, TRUE);
        if (FAILED(result))
            return result;

        ComPtr<IMFSourceReader> reader;
        result = MFCreateSourceReaderFromByteStream(stream.Get(), attributes.Get(), reader.GetAddressOf());
        if (FAILED(result))
            return result;

        constexpr DWORD video = static_cast<DWORD>(MF_SOURCE_READER_FIRST_VIDEO_STREAM);
        result = reader->SetStreamSelection(static_cast<DWORD>(MF_SOURCE_READER_ALL_STREAMS), FALSE);
        if (FAILED(result))
            return result;
        result = reader->SetStreamSelection(video, TRUE);
        if (FAILED(result))
            return result;

        ComPtr<IMFMediaType> requestedType;
        result = MFCreateMediaType(requestedType.GetAddressOf());
        if (FAILED(result))
            return result;
        result = requestedType->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
        if (FAILED(result))
            return result;
        result = requestedType->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32);
        if (FAILED(result))
            return result;
        result = reader->SetCurrentMediaType(video, nullptr, requestedType.Get());
        if (FAILED(result))
            return result;

        PROPVARIANT duration{};
        if (SUCCEEDED(reader->GetPresentationAttribute(static_cast<DWORD>(MF_SOURCE_READER_MEDIASOURCE), MF_PD_DURATION, &duration))
            && duration.vt == VT_UI8 && duration.uhVal.QuadPart <= INT64_MAX)
            info.Duration = static_cast<LONGLONG>(duration.uhVal.QuadPart);
        PropVariantClear(&duration);

        for (int attempt = 0; attempt < 64; ++attempt)
        {
            ComPtr<IMFSample> frame;
            DWORD flags = 0;
            result = reader->ReadSample(video, 0, nullptr, &flags, nullptr, frame.GetAddressOf());
            if (FAILED(result))
                return result;
            if ((flags & MF_SOURCE_READERF_ERROR) != 0)
                return MF_E_INVALIDMEDIATYPE;
            if (frame)
            {
                ComPtr<IMFMediaBuffer> buffer;
                result = frame->ConvertToContiguousBuffer(buffer.GetAddressOf());
                if (FAILED(result))
                    return result;
                ComPtr<IMFMediaType> actualType;
                result = reader->GetCurrentMediaType(video, actualType.GetAddressOf());
                if (FAILED(result))
                    return result;
                return CopyThumbnail(buffer.Get(), actualType.Get(), pixels, limit, info);
            }
            if ((flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0)
                break;
        }
        return MF_E_END_OF_STREAM;
    }
}

extern "C" __declspec(dllexport) HRESULT WINAPI MW_ReadThumbnail(
    PCWSTR path, BYTE* pixels, UINT limit, ThumbnailInfo* info) noexcept
{
    if (!path || !pixels || !info || limit == 0 || limit > 1024)
        return E_INVALIDARG;

    *info = {};
    const auto initialized = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    if (FAILED(initialized))
        return initialized;
    ComScope com;
    return ReadThumbnail(path, pixels, limit, *info);
}
