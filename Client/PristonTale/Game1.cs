#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using System.Diagnostics;
using PristonTale.Display;
using PristonTale.Engine3D.IO;
using PristonTale.Engine3D.Diagnostics;
using PristonTale.Engine3D.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using PristonTale.Gameplay.Screens;
using PristonTale.Gameplay.Screens.Framework;
using PristonTale.Assets;
using PristonTale.Protocol.Transport;

namespace PristonTale;

public class Game1 : Game
{
    private readonly GraphicsDeviceManager _graphics;
    private GameClient? _client;
    private GameClient Client => _client ?? throw new InvalidOperationException("Game content is not loaded.");

    private KeyboardState _lastKeyboardState;
    private readonly FrameTiming _timing = new();
    private long _lastMobilePerfLog;
    private bool _mobileFirstEndDraw;
    private readonly PresentationSettings _presentation = new();
    private readonly ClientSettingsStore _settingsStore;
    private PresentationController? _presentationController;
    private PresentationController Presentation => _presentationController ?? throw new InvalidOperationException("Presentation is not initialized.");
    private Task? _shutdown;

    private readonly string? _serverAddressOverride;

    public Game1(string? settingsPath = null, string? serverAddressOverride = null)
    {
        _serverAddressOverride = serverAddressOverride;
        Mouse.EtervaleAndroid = OperatingSystem.IsAndroid();
        Microsoft.Xna.Framework.Graphics.GraphicsDevice.EtervaleAndroidDeferredFinalizers = OperatingSystem.IsAndroid();
        _settingsStore = new ClientSettingsStore(settingsPath ?? ClientSettingsStore.DefaultPath, ConsoleClientLog.Instance);
        _presentation.Requested = _settingsStore.Load();
        if (OperatingSystem.IsAndroid())
        {
            _presentation.Requested = MobileGraphicsPolicy.Apply(_presentation.Requested);
        }
        MobileDiagnosticTrace.Mark("game_settings_loaded");
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = _presentation.Requested.WindowWidth,
            PreferredBackBufferHeight = _presentation.Requested.WindowHeight,
            GraphicsProfile = GraphicsProfile.HiDef,
            HardwareModeSwitch = !OperatingSystem.IsAndroid(),
            SynchronizeWithVerticalRetrace = _presentation.VerticalSync,
            // The scene renders into the renderer's multisampled HDR target; the back buffer receives the display
            // transform and the UI only.
            PreferMultiSampling = false
        };
        // A variable presentation step avoids repeating client work before Draw; authority remains at 20 Hz.
        IsFixedTimeStep = false;
        InactiveSleepTime = TimeSpan.Zero;
        TargetElapsedTime = TimeSpan.FromSeconds(1d / FrameTiming.TargetHz);
        Window.AllowUserResizing = !OperatingSystem.IsAndroid();
        Window.Title = "Etervale";
        Content.RootDirectory = "Content";
        IsMouseVisible = !OperatingSystem.IsAndroid();
    }

    protected override void LoadContent()
    {
        MobileDiagnosticTrace.Mark("game_load_content_begin");
        _presentationController = new PresentationController(_presentation, _settingsStore, _graphics, Window);
        MobileDiagnosticTrace.Mark("presentation_configured");
        _client = new GameClient(GraphicsDevice, Content, ResolveAssetRoot(), ResolveServerAddress(_serverAddressOverride ?? _presentation.Requested.ServerAddress), _presentation);
        Client.LoadContent();
#if DEBUG
        if (PristonTale.Gameplay.Screens.Framework.AndroidRegressionSession.Active)
        {
            Client.DiagnosticsShown = true;
        }
#endif
        MobileDiagnosticTrace.Mark("game_load_content_finished");
        // SDL/desktop cursor scaling can blur the original 32x32 TGA; the client draws it with PointClamp.
        IsMouseVisible = !OperatingSystem.IsAndroid() && !Client.HasGameCursor;
        Window.TextInput += (_, args) => Client.TypeCharacter(args.Character);
        ConsoleClientLog.Instance.Info($"[Presentation] GPU={GraphicsDevice.Adapter.DeviceName}; variable timestep; VSync={_presentation.VerticalSync}; maxFps={_presentation.Requested.MaxFps} (0=unlimited).");
    }

    // The assets beside the game or in an ancestor folder (AssetFiles.FindAssetsRoot); the game's own folder otherwise, so
    // a missing asset is reported where the files are expected.
    private static string ResolveAssetRoot() => AssetFiles.FindAssetsRoot() ?? Path.Combine(AppContext.BaseDirectory, "assets");

    // The settings' server; an address that does not parse is logged and the client uses the server on this machine.
    private static string ResolveServerAddress(string configured)
    {
        try
        {
            var address = TlsTransport.ParseAddress(configured);
            ConsoleClientLog.Instance.Info($"[Network] Server {address.Host}:{address.Port}.");
            return address.AbsoluteUri;
        }
        catch (ArgumentException exception)
        {
            ConsoleClientLog.Instance.Error($"[Settings] serverAddress: {exception.Message} Using {TlsTransport.LocalAddress}.");
            return TlsTransport.LocalAddress;
        }
    }

    protected override void Update(GameTime gameTime)
    {
        var started = Stopwatch.GetTimestamp();
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        if (_shutdown is not null)
        {
            if (_shutdown.IsCompleted)
            {
                Exit();
            }

            UpdateDiagnostics();
            base.Update(gameTime);
            _timing.RecordUpdate(Stopwatch.GetTimestamp() - started, GC.GetAllocatedBytesForCurrentThread() - allocated);
            return;
        }

        var keyboard = Keyboard.GetState();
        var escapePressed = keyboard.IsKeyDown(Keys.Escape) && !_lastKeyboardState.IsKeyDown(Keys.Escape);
        if (_presentation.AwaitingConfirmation)
        {
            _presentation.RevertRequested |= escapePressed;
            _presentation.ConfirmRequested |= keyboard.IsKeyDown(Keys.Enter) && !_lastKeyboardState.IsKeyDown(Keys.Enter);
            escapePressed = false;
        }
        if ((!OperatingSystem.IsAndroid() && GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed) || escapePressed && !Client.HandleEscape() || Client.ExitRequested)
        {
            Exit();
        }

        if (keyboard.IsKeyDown(Keys.F9) && !_lastKeyboardState.IsKeyDown(Keys.F9))
        {
            Client.ToggleDiagnostics();
        }

        Client.Update(gameTime, IsActive);
        UpdateDiagnostics();
        _lastKeyboardState = keyboard;
        base.Update(gameTime);
        _timing.RecordUpdate(Stopwatch.GetTimestamp() - started, GC.GetAllocatedBytesForCurrentThread() - allocated);
    }

    // The frame timing and the screen's status for the diagnostics F9 shows (the original's debug display); the window
    // title stays the game's name. Sampled only while shown.
    private void UpdateDiagnostics()
    {
        if (!Client.DiagnosticsShown || !_timing.TrySample(Stopwatch.GetTimestamp(), out var sample, OperatingSystem.IsAndroid() ? 30 : int.MaxValue))
        {
            return;
        }

        var limit = _presentation.Requested.FrameLimit(IsActive);
        var ceiling = limit == 0 ? "unlimited" : limit.ToString();
        Client.Diagnostics = $"FPS {sample.FramesPerSecond:F0} (cap {ceiling}, VSync {(_presentation.VerticalSync ? "on" : "off")})"
            + $"\nframe p95/p99 {sample.FrameP95Ms:F1}/{sample.FrameP99Ms:F1} ms, work {sample.WorkP95Ms:F1} ms, present {sample.PresentP95Ms:F1} ms,"
            + $" pacing {sample.PacingP95Ms:F1} ms, {sample.AllocatedBytesPerFrame / 1024:F1} KB/frame"
            + $"\n{GraphicsDevice.Viewport.Width}x{GraphicsDevice.Viewport.Height} | {Client.StatusText.Replace(" | ", "\n")}";
        // Keep the existing overlay and make captures reproducible through adb logcat.
        // This runs only while diagnostics are visible and never writes a file per frame.
        if (OperatingSystem.IsAndroid() && Stopwatch.GetElapsedTime(_lastMobilePerfLog).TotalSeconds >= 3)
        {
            _lastMobilePerfLog = Stopwatch.GetTimestamp();
            var settings = _presentation.Rendering;
            MobileDiagnosticTrace.WritePerformance(Client.Diagnostics.Replace("\n", " | ")
                + $" | quality={settings.Quality} AA={settings.AntiAliasing} MSAA={settings.MultiSampleCount}"
                + $" | realisticSky={settings.RealisticSky} IBL={settings.ImageBasedLighting}"
                + $" | AO={settings.AmbientOcclusion} contact={settings.ContactShadows} exposure={settings.AutoExposure}"
                + $" | bloom={settings.Bloom} grading={settings.ColorGrading} SSR={settings.ScreenSpaceReflections}"
                + $" | volumetric={settings.VolumetricLight} localLightLimit={settings.LocalLightLimit}"
                + FormattableString.Invariant($" | allocBytes/frame update={sample.UpdateBytesPerFrame:F1} draw={sample.DrawBytesPerFrame:F1} present={sample.PresentBytesPerFrame:F1}")
                + $" | gcCollectionsTotal gen0={GC.CollectionCount(0)} gen1={GC.CollectionCount(1)} gen2={GC.CollectionCount(2)}"
                + $" | finalizersQueued={GraphicsDevice.EtervaleNativeFinalizersQueued}"
                + $" finalizersDrained={GraphicsDevice.EtervaleNativeFinalizersDrained}"
                + $" finalizersRejected={GraphicsDevice.EtervaleNativeFinalizersRejected}");
        }
    }

    protected override void Draw(GameTime gameTime)
    {
        var started = Stopwatch.GetTimestamp();
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        Client.Draw();
        base.Draw(gameTime);
        _timing.RecordDraw(started, Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread() - allocated);
    }

    protected override void OnExiting(object sender, ExitingEventArgs args)
    {
        if (_client is { } client && _presentationController is { } presentation)
        {
            if (_shutdown is null)
            {
                presentation.CaptureWindowPlacement();
            }

            _shutdown ??= Task.WhenAll(client.BeginShutdown(), presentation.CompleteAsync());
            args.Cancel = !_shutdown.IsCompleted;
        }

        base.OnExiting(sender, args);
    }

    protected override void EndDraw()
    {
        var started = Stopwatch.GetTimestamp();
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        base.EndDraw();
        _timing.RecordPresentation(Stopwatch.GetTimestamp() - started, GC.GetAllocatedBytesForCurrentThread() - allocated);
        if (OperatingSystem.IsAndroid() && !_mobileFirstEndDraw)
        {
            _mobileFirstEndDraw = true;
            MobileDiagnosticTrace.Mark("first_end_draw_returned");
        }
        if (_shutdown is null)
        {
            Presentation.CaptureWindowSize(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
#if DEBUG
            PristonTale.Display.AndroidRegressionScenario.Tick(_presentation);
#endif
            Presentation.UpdateBoundary();
        }

        _timing.RecordPacing(Presentation.Pace(IsActive));
    }

    protected override void UnloadContent()
    {
        IsMouseVisible = !OperatingSystem.IsAndroid();
        _client?.Dispose();
        base.UnloadContent();
    }
}
