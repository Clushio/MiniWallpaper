#pragma once

#include <Windows.h>

struct Player;

enum class PlaybackState : int
{
    Opening,
    Playing,
    Paused,
    Ended,
};

enum class ScaleMode : int
{
    Fit,
    Fill,
};

struct RenderingStats
{
    UINT64 presentedFrames;
    UINT videoWidth;
    UINT videoHeight;
    UINT renderWidth;
    UINT renderHeight;
    UINT usesWarp;
};

extern "C"
{
    __declspec(dllexport) HRESULT WINAPI MW_Open(HWND target, PCWSTR path, Player** player) noexcept;
    __declspec(dllexport) HRESULT WINAPI MW_Play(Player* player) noexcept;
    __declspec(dllexport) HRESULT WINAPI MW_Pause(Player* player) noexcept;
    __declspec(dllexport) HRESULT WINAPI MW_Configure(Player* player, int volume, ScaleMode scale) noexcept;
    __declspec(dllexport) HRESULT WINAPI MW_SetDesktopLimit(Player* player, BOOL enabled) noexcept;
    __declspec(dllexport) HRESULT WINAPI MW_GetRenderingStats(Player* player, RenderingStats* stats) noexcept;
    __declspec(dllexport) HRESULT WINAPI MW_Update(Player* player, PlaybackState* state) noexcept;
    __declspec(dllexport) void WINAPI MW_Close(Player* player) noexcept;
}
