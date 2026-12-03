using Android.App;
using Android.Content;
using Android.OS;
using Android.Util;
using Android.Widget;
using Microsoft.Xna.Framework;
using PristonTale;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace EtervaleAndroidGame;

[Activity(Label = "Etervale", MainLauncher = true, Exported = true)]
public sealed class MainActivity : Activity
{
    private const string SdlActivity = "org.libsdl.app.EtervaleSDLActivity";
    private static readonly TimeSpan ActivityTimeout = TimeSpan.FromSeconds(15);
    private static int _running;

    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        AppContext.SetSwitch("Etervale.Content.ReflectionReaders", false);
        var layout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var start = new Button(this) { Text = "Start game" };
        var status = new TextView(this) { Text = "Client settings and assets must be present in app storage." };
        layout.AddView(start);
        layout.AddView(status);
        SetContentView(layout);
        start.Click += async (_, _) => await StartGameAsync(start, status);
    }

    private async Task StartGameAsync(Button start, TextView status)
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            status.Text = "A game session is still active.";
            return;
        }

        start.Enabled = false;
        try
        {
            var root = GetExternalFilesDir(null)?.AbsolutePath ?? FilesDir?.AbsolutePath
                ?? throw new IOException("Application storage is unavailable.");
            var settingsPath = Path.Combine(root, "client-settings.json");
            var assetRoot = Path.Combine(root, "assets");
            if (!Directory.Exists(assetRoot))
            {
                throw new DirectoryNotFoundException(assetRoot);
            }

            var provider = new ApkContentProvider(ApplicationContext?.Assets ?? throw new IOException("APK assets are unavailable."));
            await RunSessionAsync(settingsPath, assetRoot, provider);
            if (!IsDestroyed)
            {
                status.Text = "Game stopped.";
            }
        }
        catch (Exception exception)
        {
            Log.Error("Etervale", exception.ToString());
            if (!IsDestroyed)
            {
                status.Text = exception.GetBaseException().Message;
            }
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
            if (!IsDestroyed)
            {
                start.Enabled = true;
            }
        }
    }

    private async Task RunSessionAsync(string settingsPath, string assetRoot, ApkContentProvider provider)
    {
        // Java session operations run on the Android main looper. Only the game runs on the worker.
        using var activityClass = Java.Lang.Class.ForName(SdlActivity)
            ?? throw new InvalidOperationException("SDL activity class is unavailable.");
        using var stringClass = Java.Lang.Class.ForName("java.lang.String")!;
        using var runnableClass = Java.Lang.Class.ForName("java.lang.Runnable")!;
        using var token = new Java.Lang.String(Guid.NewGuid().ToString("N"));
        using var reserve = activityClass.GetMethod("reserveSession", new[] { stringClass })!;
        using var open = activityClass.GetMethod("sessionOpen", new[] { stringClass })!;
        using var ready = activityClass.GetMethod("surfaceReady", new[] { stringClass })!;
        using var begin = activityClass.GetMethod("beginManagedSession", new[] { stringClass, runnableClass })!;
        using var complete = activityClass.GetMethod("completeSession", new[] { stringClass })!;
        using var shutdown = new CancellationTokenSource();
        using var stop = new Java.Lang.Runnable(shutdown.Cancel);
        if (!CallFlag(reserve, token))
        {
            throw new InvalidOperationException("The previous SDL session has not finished.");
        }

        try
        {
            using var intent = new Intent().SetClassName(PackageName!, SdlActivity);
            intent.PutExtra("etervale.session", token.ToString());
            StartActivity(intent);
            await WaitForSurfaceAsync(open, ready, token);
            if (!CallFlag(begin, token, stop))
            {
                throw new InvalidOperationException("SDL surface is no longer ready.");
            }

            await Task.Factory.StartNew(() =>
            {
                if (shutdown.IsCancellationRequested)
                {
                    return;
                }

                TitleContainer.ContentProvider = provider;
                try
                {
                    using var input = new AndroidClientInput();
                    using var game = new Game1(settingsPath, assetRoot, surfaceOwnedDisplay: true,
                        shutdownRequested: shutdown.Token, platformInput: input);
                    game.RunHosted();
                }
                finally
                {
                    TitleContainer.ContentProvider = null;
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        finally
        {
            // No call to nativeQuit or release of the Java reservation before the worker has disposed Game1.
            using var ignored = complete.Invoke(null, new Java.Lang.Object[] { token });
            var started = Stopwatch.GetTimestamp();
            while (CallFlag(open, token))
            {
                if (Stopwatch.GetElapsedTime(started) >= ActivityTimeout)
                {
                    throw new InvalidOperationException("SDL activity has not completed teardown; a new game cannot start yet.");
                }

                await Task.Delay(25);
            }
        }
    }

    private async Task WaitForSurfaceAsync(Java.Lang.Reflect.Method open, Java.Lang.Reflect.Method ready, Java.Lang.String token)
    {
        var started = Stopwatch.GetTimestamp();
        while (!IsFinishing && !IsDestroyed && Stopwatch.GetElapsedTime(started) < ActivityTimeout && CallFlag(open, token))
        {
            if (CallFlag(ready, token))
            {
                return;
            }

            await Task.Delay(25);
        }

        throw new InvalidOperationException("SDL activity closed or its surface did not become ready.");
    }

    private static bool CallFlag(Java.Lang.Reflect.Method method, params Java.Lang.Object[] arguments)
    {
        using var result = method.Invoke(null, arguments);
        return result is Java.Lang.Boolean value && value.BooleanValue();
    }
}
