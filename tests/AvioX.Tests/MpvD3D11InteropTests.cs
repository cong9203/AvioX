using System.Runtime.InteropServices;
using AvioX.App.Controls;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using AvioX.Media.Mpv;
using AvioX.Media.Mpv.Interop;
using Xunit;

namespace AvioX.Tests;

public sealed class MpvD3D11InteropTests
{
    [Fact]
    public void LibMpvD3D11ConstantsAndStructLayoutsMatchMpv0420Abi()
    {
        Assert.Equal("d3d11", LibMpvNative.D3D11ApiType);
        Assert.Equal(0x20006UL, LibMpvNative.MinimumD3D11ClientApiVersion);
        Assert.Equal(21, (int)MpvRenderParamType.D3D11InitParams);
        Assert.Equal(22, (int)MpvRenderParamType.D3D11Fbo);
        Assert.Equal(nint.Size, Marshal.SizeOf<MpvD3D11InitParams>());
        Assert.Equal(nint.Size, Marshal.SizeOf<MpvD3D11Fbo>());
    }

    [Theory]
    [InlineData(1920, 1080, true, D3D11NativeInterop.D3D11ResourceMiscSharedKeyedMutex | D3D11NativeInterop.D3D11ResourceMiscSharedNtHandle)]
    [InlineData(3840, 2160, false, D3D11NativeInterop.D3D11ResourceMiscSharedKeyedMutex)]
    public void CreateSharedTextureDescConfiguresRgba8KeyedMutexRenderTarget(
        int width,
        int height,
        bool useNtHandle,
        uint expectedMiscFlags)
    {
        D3D11NativeInterop.D3D11Texture2DDesc desc = D3D11NativeInterop.CreateSharedTextureDesc(width, height, useNtHandle);

        Assert.Equal((uint)width, desc.Width);
        Assert.Equal((uint)height, desc.Height);
        Assert.Equal(1u, desc.MipLevels);
        Assert.Equal(1u, desc.ArraySize);
        Assert.Equal(D3D11NativeInterop.DxgiFormatR8G8B8A8Unorm, desc.Format);
        Assert.Equal(1u, desc.SampleCount);
        Assert.Equal(0u, desc.SampleQuality);
        Assert.Equal(D3D11NativeInterop.D3D11UsageDefault, desc.Usage);
        Assert.Equal(
            D3D11NativeInterop.D3D11BindRenderTarget | D3D11NativeInterop.D3D11BindShaderResource,
            desc.BindFlags);
        Assert.Equal(0u, desc.CpuAccessFlags);
        Assert.Equal(expectedMiscFlags, desc.MiscFlags);
    }

    [Theory]
    [InlineData(0, 1080)]
    [InlineData(-1, 1080)]
    [InlineData(1920, 0)]
    [InlineData(1920, -10)]
    public void CreateSharedTextureDescRejectsNonPositiveDimensions(int width, int height)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            D3D11NativeInterop.CreateSharedTextureDesc(width, height, useNtHandle: true));
    }

    [Theory]
    [InlineData(D3D11NativeInterop.SOk, true)]
    [InlineData(D3D11NativeInterop.WaitTimeout, false)]
    [InlineData(D3D11NativeInterop.WaitAbandoned, false)]
    [InlineData(unchecked((int)0x80070057), false)]
    [InlineData(unchecked((int)0x887A0005), false)]
    public void IsAcquireSyncSuccessStrictlyRequiresSOk(int hr, bool expected)
    {
        Assert.Equal(expected, D3D11NativeInterop.IsAcquireSyncSuccess(hr));
    }

    [Fact]
    public async Task MpvMediaEngineNotifyBackendFallbackUpdatesActiveBackendWithoutNativeLibrary()
    {
        StubSettingsStore settingsStore = new();
        MpvMediaEngine engine = new(settingsStore, RenderingBackend.D3D11);

        Assert.Equal(RenderingBackend.D3D11, engine.ActiveRenderingBackend);

        engine.NotifyBackendFallback(RenderingBackend.Angle);
        Assert.Equal(RenderingBackend.Angle, engine.ActiveRenderingBackend);

        // Invalid enum normalizes safely to Angle fallback.
        engine.NotifyBackendFallback((RenderingBackend)999);
        Assert.Equal(RenderingBackend.Angle, engine.ActiveRenderingBackend);

        Assert.Throws<ArgumentException>(() => engine.InitializeD3D11(nint.Zero));

        await engine.DisposeAsync();
    }

    private sealed class StubSettingsStore : ISettingsStore
    {
        public AppSettings Current => AppSettings.Default;

        public event EventHandler<AppSettings>? SettingsChanged { add { } remove { } }

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current);

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<AppSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current);
    }
}
