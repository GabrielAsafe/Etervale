using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Util;
using Android.Widget;
using PristonTale.Engine3D.Diagnostics;

[assembly: UsesPermission(Android.Manifest.Permission.Internet)]

namespace EtervaleAndroidGame;

[Activity(Label = "Etervale", MainLauncher = true, Exported = true,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public sealed partial class MainActivity : Activity
{
    private static int _gameRunning;

    private async Task WaitForSurfaceAsync()
    {
        using var activityClass = Java.Lang.Class.ForName("org.libsdl.app.EtervaleSDLActivity")
            ?? throw new InvalidOperationException("SDL activity class is unavailable.");
        using var method = activityClass.GetMethod("surfaceReady", Array.Empty<Java.Lang.Class>())
            ?? throw new InvalidOperationException("SDL readiness method is unavailable.");
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!IsFinishing && !IsDestroyed && System.Diagnostics.Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(15))
        {
            using var result = method.Invoke(null, Array.Empty<Java.Lang.Object>());
            if (result is Java.Lang.Boolean ready && ready.BooleanValue())
            {
                return;
            }

            await Task.Delay(25);
        }

        throw new InvalidOperationException("SDL surface did not become ready.");
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        MobileDiagnosticTrace.Start(static (tag, message) => Android.Util.Log.Info(tag, message));
        base.OnCreate(savedInstanceState);

        RequestWindowFeature(Android.Views.WindowFeatures.NoTitle);
        ActionBar?.Hide();


        var scroll = new ScrollView(this) { FillViewport = true };

        var column = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical
        };

        int Dp(float value) =>
            (int)(value * Resources!.DisplayMetrics!.Density + .5f);

        var background = Android.Graphics.Color.ParseColor("#10141B");
        var foreground = Android.Graphics.Color.ParseColor("#F1EEE5");
        var gold = Android.Graphics.Color.ParseColor("#D6B477");

        scroll.SetBackgroundColor(background);
        column.SetPadding(Dp(20), Dp(28), Dp(20), Dp(20));

        var title = new TextView(this)
        {
            Text = "ETERVALE",
            TextSize = 32,
            Gravity = Android.Views.GravityFlags.Center
        };

        title.SetTextColor(gold);
        title.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);

        var subtitle = new TextView(this)
        {
            Text = "O teu mundo, a tua aventura.",
            TextSize = 15,
            Gravity = Android.Views.GravityFlags.Center
        };

        subtitle.SetTextColor(foreground);
        subtitle.SetPadding(0, 0, 0, Dp(24));

        column.AddView(title);
        column.AddView(subtitle);

        Button Choice(string name, string description)
        {
            var button = new Button(this)
            {
                Text = name + "\n" + description,
                TextSize = 16,
                Gravity = Android.Views.GravityFlags.CenterVertical
                    | Android.Views.GravityFlags.Start
            };

            button.SetAllCaps(false);
            button.SetTextColor(foreground);
            button.SetPadding(Dp(16), Dp(12), Dp(16), Dp(12));

            var frame = new Android.Graphics.Drawables.GradientDrawable();
            frame.SetColor(Android.Graphics.Color.ParseColor("#202731"));
            frame.SetCornerRadius(Dp(10));
            frame.SetStroke(Dp(1), Android.Graphics.Color.ParseColor("#46505C"));

            button.Background = frame;

            var layout = new LinearLayout.LayoutParams(-1, -2);
            layout.BottomMargin = Dp(10);
            column.AddView(button, layout);

            return button;
        }

        var offline = Choice("Jogar offline",
            "Continuar a aventura no teu próprio mundo.");

        var shareLan = new CheckBox(this)
        {
            Text = "Permitir amigos na rede local"
        };

        shareLan.SetTextColor(foreground);
        shareLan.SetPadding(Dp(8), 0, 0, Dp(12));
        column.AddView(shareLan);

        var multiplayer = Choice("Multijogador local",
            "Entrar no mundo de um amigo por IP.");

        var online = Choice("Jogar online",
            "Conectar a um servidor Etervale.");

        var characters = Choice("Gerir personagens",
            "Importar e exportar — Criar, importar e exportar.");

        characters.Click += async (_, _) => await ManageLocalAccountsAsync();

        var status = new TextView(this)
        {
            Text = "ETERVALE 1.1 — experimental",
            TextSize = 14
        };

        status.SetTextColor(gold);
        column.AddView(status);

        scroll.AddView(column);
        SetContentView(scroll);
        MobileDiagnosticTrace.Mark("launcher_view_set");

#if !DEBUG
        offline.Enabled = false;
        shareLan.Enabled = false;
#endif

        async Task LaunchAsync(bool local, bool lan, string? endpoint = null)
        {
            if (_accountOperation) return;
            if (local && !await ChooseLocalAccountAsync()) return;
            if (Interlocked.CompareExchange(ref _gameRunning, 1, 0) != 0)
                return;

            offline.Enabled = shareLan.Enabled = false;
            multiplayer.Enabled = online.Enabled = false;

            MobileDiagnosticTrace.Mark("auto_start_clicked");
            status.Text = "A iniciar Game1 (Etervale 3D)...";
#if DEBUG
            Microsoft.Extensions.Hosting.IHost? localHost = null;
#endif
            try
            {
                // O game loop SDL/Vulkan deve correr numa thread propria.
                // ETERVALE_ANDROID_CONTENT_V3
                EtervaleAndroidContentProvider.Configure(this);
                MobileDiagnosticTrace.Mark("content_provider_configured");
                // ETERVALE_ANDROID_V5
                PristonTale.Gameplay.UI.LoginPanel.AndroidKeyboardRequested = EtervaleAndroidSoftKeyboard.SetVisible;
                PristonTale.Gameplay.UI.Chat.HudChat.AndroidKeyboardRequested = EtervaleAndroidSoftKeyboard.SetVisible;
                string androidSettingsPath = EtervaleAndroidStartup.PrepareSettings(this);
                if (GetSystemService(ActivityService) is ActivityManager manager)
                {
                    var memory = new ActivityManager.MemoryInfo();
                    manager.GetMemoryInfo(memory);

                    bool lowMemory = memory.TotalMem < 3584L * 1024 * 1024;

                    System.Environment.SetEnvironmentVariable(
                        "ETERVALE_ANDROID_LOW_MEMORY",
                        lowMemory ? "1" : "0");

                    Log.Info("ETERVALE_3D",
                        $"RAM total={memory.TotalMem / 1048576} MiB; " +
                        $"disponivel={memory.AvailMem / 1048576} MiB; " +
                        $"perfil leve={lowMemory}");
                }

                MobileDiagnosticTrace.Mark("settings_prepared");
#if DEBUG
                var privateRoot = FilesDir!.AbsolutePath;
                if (local)
                {
                    status.Text = "A iniciar servidor local...";
                    var assetsRoot = Path.Combine(Directory.GetCurrentDirectory(), "assets");
                    localHost = await Task.Run(() =>
                        EtervaleAndroidServer.StartAsync(privateRoot, assetsRoot, lan));

                    if (lan && !await ShowLanAddressAsync(privateRoot))
                    {
                        status.Text = "Mundo local cancelado.";
                        return;
                    }

                    androidSettingsPath = EtervaleAndroidServer.LocalSettings(
                        privateRoot, androidSettingsPath);
                }
#endif
#if DEBUG
                PristonTale.Gameplay.Screens.Framework.AndroidRegressionSession.LoadOnce(FilesDir!.AbsolutePath);
#endif
                // ETERVALE_ANDROID_SDL_BRIDGE_V2
                // Abre a Activity SDL que cria SurfaceView, contexto JNI e janela nativa.
                // Espera inicializacao da Activity antes de entrar no Game1.Run().
                var intent = new Intent();
                intent.SetClassName(PackageName!, "org.libsdl.app.EtervaleSDLActivity");
                StartActivity(intent);
                MobileDiagnosticTrace.Mark("sdl_activity_start_returned");
                await WaitForSurfaceAsync();
                MobileDiagnosticTrace.Mark("sdl_surface_ready");
                await Task.Run(() =>
                {
                    MobileDiagnosticTrace.Mark("game_constructor_begin");
                    using var game = new PristonTale.Game1(androidSettingsPath, endpoint);
                    MobileDiagnosticTrace.Mark("game_run_begin");
                    game.Run();
                });
                status.Text = "Game1 terminou.";
            }
            catch (Exception ex)
            {
                var root = ex.GetBaseException();
                Log.Error("ETERVALE_3D", ex.ToString());
                status.Text = "Falha ao iniciar o motor 3D: " +
                    root.GetType().Name + ": " + root.Message;
            }
            finally
            {
#if DEBUG
                if (localHost is not null)
                {
                    await EtervaleAndroidServer.StopAsync(localHost);
                }
#endif
                Interlocked.Exchange(ref _gameRunning, 0);
                multiplayer.Enabled = online.Enabled = true;
#if DEBUG
                offline.Enabled = shareLan.Enabled = true;
#endif
            }
        }

        void Connect(bool lan)
        {
            var root = FilesDir!.AbsolutePath;
            var saved = Path.Combine(root, lan ? "lan-address.txt" : "online-address.txt");
            var previous = File.Exists(saved) ? File.ReadAllText(saved) : "";

            if (!lan && string.IsNullOrWhiteSpace(previous))
            {
                var original = Path.Combine(
                    GetExternalFilesDir(null)?.AbsolutePath ?? root,
                    "client-settings.json");

                if (File.Exists(original))
                {
                    try
                    {
                        using var json = System.Text.Json.JsonDocument.Parse(
                            File.ReadAllBytes(original));

                        if (json.RootElement.TryGetProperty("serverAddress", out var value))
                            previous = value.GetString() ?? "";
                    }
                    catch (System.Text.Json.JsonException) { }
                }
            }

            var form = new LinearLayout(this)
            {
                Orientation = Orientation.Vertical
            };

            form.SetPadding(Dp(20), Dp(12), Dp(20), Dp(12));

            var addressInput = new EditText(this)
            {
                Hint = "IP ou domínio:porta"
            };

            addressInput.SetSingleLine(true);

            var pinInput = new EditText(this)
            {
                Hint = "SHA-256 (64 caracteres)"
            };

            pinInput.SetSingleLine(true);

            var addressLabel = new TextView(this)
            {
                Text = "Endereço do servidor"
            };

            var pinLabel = new TextView(this)
            {
                Text = lan
                    ? "Pin TLS do anfitrião (obrigatório)"
                    : "Pin TLS (se necessário)"
            };

            var message = new TextView(this)
            {
                Text = "Podes colar a ligação completa enviada pelo anfitrião."
            };

            void FillConnection(string value)
            {
                var uri = PristonTale.Protocol.Transport.TlsTransport
                    .ParseAddress(value);

                var policy = PristonTale.Protocol.Transport
                    .ServerCertificatePolicy.FromAddress(uri);

                addressInput.Text = uri.GetLeftPart(UriPartial.Authority);

                pinInput.Text = policy.PinnedSha256 is { } pin
                    ? Convert.ToHexString(pin)
                    : "";
            }

            string ConnectionAddress()
            {
                var uri = PristonTale.Protocol.Transport.TlsTransport
                    .ParseAddress(addressInput.Text ?? "");

                var pin = (pinInput.Text ?? "")
                    .Replace(":", "")
                    .Replace(" ", "")
                    .Trim();

                var original = PristonTale.Protocol.Transport
                    .ServerCertificatePolicy.FromAddress(uri);

                if (pin.Length > 0)
                {
                    if (pin.Length != 64 || !pin.All(char.IsAsciiHexDigit))
                        throw new ArgumentException(
                            "O pin TLS deve ter 64 caracteres hexadecimais.");

                    if (original.PinnedSha256 is { } existing
                        && !Convert.ToHexString(existing)
                            .Equals(pin, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException(
                            "Os dois pins TLS são diferentes.");

                    uri = new UriBuilder(uri)
                    {
                        Query = "cert=" + pin
                    }.Uri;
                }

                var policy = PristonTale.Protocol.Transport
                    .ServerCertificatePolicy.FromAddress(uri);

                if (lan && policy.PinnedSha256 is null)
                    throw new ArgumentException(
                        "Introduz o pin TLS ou cola a ligação do anfitrião.");

                return uri.AbsoluteUri;
            }

            if (!string.IsNullOrWhiteSpace(previous))
            {
                try
                {
                    FillConnection(previous);
                }
                catch (ArgumentException)
                {
                    addressInput.Text = previous;
                }
            }

            var paste = new Button(this)
            {
                Text = "Colar ligação completa"
            };

            paste.SetAllCaps(false);

            paste.Click += (_, _) =>
            {
                try
                {
                    var clipboard = GetSystemService(ClipboardService)
                        as Android.Content.ClipboardManager;

                    var clip = clipboard?.PrimaryClip;

                    var value = clip is not null && clip.ItemCount > 0
                        ? clip.GetItemAt(0)?.CoerceToText(this)?.ToString()
                        : null;

                    if (string.IsNullOrWhiteSpace(value))
                        throw new ArgumentException(
                            "Não existe uma ligação copiada.");

                    FillConnection(value);
                    message.Text = "Ligação importada.";
                }
                catch (Exception ex)
                {
                    message.Text = ex.Message;
                }
            };

            var copy = new Button(this)
            {
                Text = "Copiar ligação"
            };

            copy.SetAllCaps(false);

            copy.Click += (_, _) =>
            {
                try
                {
                    CopyConnection(ConnectionAddress());
                    message.Text = "Ligação copiada.";
                }
                catch (Exception ex)
                {
                    message.Text = ex.Message;
                }
            };

            var play = new Button(this)
            {
                Text = "Jogar"
            };

            play.SetAllCaps(false);

            form.AddView(addressLabel);
            form.AddView(addressInput);
            form.AddView(pinLabel);
            form.AddView(pinInput);
            form.AddView(paste);
            form.AddView(copy);
            form.AddView(message);
            form.AddView(play);

            var formScroll = new ScrollView(this);
            formScroll.AddView(form);

            var builder = new AlertDialog.Builder(this);
            builder.SetTitle(lan ? "Mundo de um amigo" : "Servidor Etervale");
            builder.SetView(formScroll);
            builder.SetNegativeButton("Cancelar", (_, _) => { });

            var dialog = builder.Show();

            play.Click += async (_, _) =>
            {
                try
                {
                    var endpoint = ConnectionAddress();



                    play.Enabled = false;
                    dialog?.Dismiss();

                    if (await ChooseRemoteAccountAsync(endpoint))
                    {
                        File.WriteAllText(saved, endpoint);
                        await LaunchAsync(false, false, endpoint);
                    }
                }
                catch (Exception ex)
                {
                    message.Text = ex.Message;
                    status.Text = ex.Message;
                }
            };
        }

        offline.Click += async (_, _) =>
            await LaunchAsync(true, shareLan.Checked);

        multiplayer.Click += (_, _) => Connect(true);
        online.Click += (_, _) => Connect(false);

#if DEBUG
        // Preservar os testes automatizados que exigem auto-arranque.
        if (File.Exists(Path.Combine(FilesDir!.AbsolutePath, ".etervale-e2e-request")))
            column.Post(async () => await LaunchAsync(
                File.Exists(Path.Combine(FilesDir!.AbsolutePath, "local-server-test")),
                false));
#endif
    }

    private void CopyConnection(string address)
    {
        var clipboard = GetSystemService(ClipboardService)
            as Android.Content.ClipboardManager;

        if (clipboard is null)
            throw new InvalidOperationException(
                "Área de transferência indisponível.");

        clipboard.PrimaryClip =
            ClipData.NewPlainText("Etervale", address);

        Toast.MakeText(this, "Ligação copiada.",
            ToastLength.Short)?.Show();
    }

    private void ShareConnection(string address)
    {
        var intent = new Intent(Intent.ActionSend);
        intent.SetType("text/plain");
        intent.PutExtra(Intent.ExtraText, address);

        var chooser = Intent.CreateChooser(
            intent, "Partilhar mundo Etervale");

        if (chooser is not null)
            StartActivity(chooser);
    }

#if DEBUG
    private Task<bool> ShowLanAddressAsync(string privateRoot)
    {
        using var certificate =
            System.Security.Cryptography.X509Certificates.X509CertificateLoader
                .LoadPkcs12FromFile(
                    Path.Combine(privateRoot, "local-server", "server-certificate.pfx"),
                    null);

        var pin = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(certificate.RawData));

        var addresses = new List<string>();

        try
        {
            foreach (var adapter in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                foreach (var address in adapter.GetIPProperties().UnicastAddresses)
                {
                    var ip = address.Address;

                    if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                        && !System.Net.IPAddress.IsLoopback(ip))
                    {
                        addresses.Add($"tcp://{ip}:10009?cert={pin}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("ETERVALE_SERVER", ex.Message);
        }

        var panel = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical
        };

        panel.SetPadding(24, 16, 24, 16);

        foreach (var address in addresses.Distinct())
        {
            var endpoint = new TextView(this)
            {
                Text = address,
                TextSize = 14
            };

            endpoint.SetTextIsSelectable(true);
            panel.AddView(endpoint);

            var copy = new Button(this)
            {
                Text = "Copiar ligação"
            };

            copy.SetAllCaps(false);
            copy.Click += (_, _) => CopyConnection(address);

            var share = new Button(this)
            {
                Text = "Partilhar ligação"
            };

            share.SetAllCaps(false);
            share.Click += (_, _) => ShareConnection(address);

            panel.AddView(copy);
            panel.AddView(share);
        }

        if (addresses.Count == 0)
        {
            panel.AddView(new TextView(this)
            {
                Text = "Nenhum endereço IPv4 disponível. Liga-te à rede local."
            });
        }

        var scroll = new ScrollView(this);
        scroll.AddView(panel);

        var result = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("Partilhar mundo");
        builder.SetMessage(
            "Escolhe o endereço da tua rede local e partilha a ligação completa.");
        builder.SetView(scroll);
        builder.SetCancelable(false);
        builder.SetNegativeButton("Cancelar",
            (_, _) => result.TrySetResult(false));
        builder.SetPositiveButton("Entrar no mundo",
            (_, _) => result.TrySetResult(true));
        builder.Show();

        return result.Task;
    }
#endif
}
