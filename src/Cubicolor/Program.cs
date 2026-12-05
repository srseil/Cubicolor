using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Cubicolor.App;
using Cubicolor.Audio;
using Cubicolor.Game;
using Cubicolor.Platform;
using Cubicolor.Platform.D3D11;
using Cubicolor.Platform.Linux;
using Cubicolor.Platform.Mac;
using Cubicolor.Platform.Metal;
using Cubicolor.Platform.Vulkan;
using Cubicolor.Platform.Windows;
using Cubicolor.Render;
using Cubicolor.Simulation.Input;
using Cubicolor.Simulation.Levels;
using Cubicolor.Simulation.Saves;
using Cubicolor.Utilities;

namespace Cubicolor;

// The composition root: options, the platform, the services, the loop.
internal static class Program
{
    private const string Usage = """
        Cubicolor [options]
          --headless              no window: render offscreen at a fixed 60 frames a second
          --script <file>         run a script of commands (see App/Script.cs); the run ends with it
          --exec "<commands>"     the same, inline, ';'-separated
          --playthrough <file>    play the whole game from a first start to Quit, with the solutions in the file
                                  (tests/Cubicolor.Tests/Fixtures/solutions.txt); any warning fails it. Two
                                  minutes headless, 25 in a window
          --size <W>x<H>          headless frame size in pixels (default 1280x720)
          --level <name>          start in a level, e.g. normal03
          --language <code>       show the game in a language (en, fr, de, es, zh-Hans, ru, pt-BR, ja, ko, pl);
                                  headless runs are in English otherwise
          --data-dir <dir>        where progress, settings and the log live (headless and scripted default: a
                                  fresh temporary one, and never Steam)
          --timeout <seconds>     fail a run that takes longer
          --capture-audio <wav>   headless: write what the game played to a WAV file
          --record <file>         headless: write every frame's pixels to a file, raw RGBA (a named pipe
                                  into ffmpeg makes a video of it)
          --art <dir>             render the Steam store and library images, the icon and screenshots into <dir>
          --check-steam           whether the Steam library beside the game has everything it calls (Steam isn't started)
          --achievement <difficulty> grant|clear
                                  give or take the account's achievement for normal, smart or genius, through Steam
          --perf                  headless: report frame times (CPU, GPU), draw calls and allocations at the end;
                                  in a window: log frames drawn, still and hidden and the CPU used, every 5 s
        """;

    // What the operating system provides for every run, windowed or not: an offscreen renderer, glyphs, the
    // controls screen's key labels and symbols, and where saves go.
    private sealed record Host(SaveLocations.Platform Saves, Func<Func<(int Width, int Height)>, IRenderer> Offscreen, IFontLoader Fonts,
                               Func<string, float, GlyphInk?>? Symbols, Func<Key, string> KeyName, Func<Key, string?> KeySymbol);

    // Linux has no symbol font every desktop ships, so its symbols come from PromptFont in the game's own fonts.
    private static readonly Host Native = OperatingSystem.IsWindows()
        ? new(SaveLocations.Platform.Windows, size => new D3D11Renderer(IntPtr.Zero, size, vsync: false), new DirectWriteFontLoader(),
            SegoeSymbols.Rasterize, ScanCodes.Name, SegoeSymbols.For)
        : OperatingSystem.IsLinux()
        ? new(SaveLocations.Platform.Linux, size => new VulkanRenderer(IntPtr.Zero, 0, size, vsync: false), new FreeTypeFontLoader(),
            (name, pixels) => PromptSymbols.Rasterize(Path.Combine(AssetsDirectory(), "fonts"), name, pixels), LinuxKeys.Name, PromptSymbols.For)
        : new(SaveLocations.Platform.MacOS, size => new MetalRenderer(IntPtr.Zero, size, vsync: false), new CoreTextFontLoader(),
            SymbolImages.Rasterize, KeyCodes.Name, KeyCodes.Symbol);

    private static int Main(string[] args)
    {
        if (OperatingSystem.IsWindows()) Win32.AttachParentConsole();
        string? rosetta = Rosetta.LeaveIfTranslated(args);
        bool headless = false;
        string? script = null, level = null, dataDir = null, captureAudio = null, record = null, art = null, playthrough = null;
        bool perf = false;
        Language? language = null;
        int width = 1280, height = 720;
        double timeout = double.PositiveInfinity;
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--headless": headless = true; break;
                    case "--script": script = File.ReadAllText(args[++i]); break;
                    case "--exec": script = args[++i]; break;
                    case "--playthrough": playthrough = args[++i]; break;
                    case "--level": level = args[++i]; break;
                    case "--language":
                        language = Languages.FromCode(args[++i]) ?? throw new ArgumentException($"No language {args[i]}");
                        break;
                    case "--data-dir": dataDir = args[++i]; break;
                    case "--capture-audio": captureAudio = args[++i]; break;
                    case "--record": record = args[++i]; break;
                    case "--art": art = args[++i]; headless = true; break;
                    case "--perf": perf = true; break;
                    case "--check-steam": return Steam.Check() ? 0 : 1;
                    case "--achievement":
                    {
                        Difficulty difficulty = Enum.Parse<Difficulty>(args[++i], ignoreCase: true);
                        bool grant = args[++i] switch
                        {
                            "grant" => true,
                            "clear" => false,
                            _ => throw new ArgumentException($"--achievement takes grant or clear, not {args[i]}"),
                        };
                        return Steam.ChangeAchievement(difficulty, grant) ? 0 : 1;
                    }
                    case "--timeout": timeout = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                    case "--size":
                        string[] parts = args[++i].Split('x');
                        (width, height) = (int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
                        break;
                    case "--help": Console.WriteLine(Usage); return 0;
                    default: throw new ArgumentException($"Unknown option {args[i]}");
                }
            }
        }
        catch (Exception e) when (e is ArgumentException or FormatException or IndexOutOfRangeException or IOException)
        {
            Console.Error.WriteLine($"{e.Message}\n{Usage}");
            return 2;
        }

        string assets = AssetsDirectory();
        if (playthrough != null)
        {
            try
            {
                script = Playthrough.Script(playthrough, Path.Combine(assets, "levels"));
            }
            catch (IOException e)
            {
                Console.Error.WriteLine(e.Message);
                return 2;
            }
        }
        bool temporary = (headless || script != null) && dataDir == null;
        if (temporary) dataDir = Path.Combine(Path.GetTempPath(), "cubicolor-" + Guid.NewGuid().ToString("N"));
        SaveLocations locations = dataDir != null
            ? new SaveLocations(dataDir, [], [])
            : SaveLocations.For(Native.Saves, Environment.GetEnvironmentVariable, InstallDirectories());
        using LogFile? logFile = headless ? null : LogFile.Open(locations.DataDirectory);
        var problems = new List<string>();
        Log.SetSink((severity, message) =>
        {
            Console.Error.WriteLine($"[{severity}] {message}");
            logFile?.Write(severity, message);
            if (severity >= LogLevel.Warn) problems.Add(message);
        }, LogLevel.Info);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error($"Crashed: {e.ExceptionObject}");
        Log.Info(LogFile.Machine(MenuScreen.Version));
        if (rosetta != null) Log.Warn(rosetta);

        SaveStore saves = SaveStore.Load(locations);
        foreach (string source in saves.Sources) Log.Info($"Loaded {source}");

        try
        {
            int played = Play();
            if (playthrough == null || played != 0) return played;
            // The next start finds everything the run left, and nothing went wrong along the way.
            Progress kept = SaveStore.Load(locations).Progress;
            if (kept.Finished.Count() != Enum.GetValues<Difficulty>().Length) Log.Error($"The next start would find {kept}");
            Log.Info(problems.Count == 0 ? "Playthrough: the whole game, without a problem" : $"Playthrough: {problems.Count} problems");
            return problems.Count == 0 ? 0 : 1;
        }
        finally
        {
            logFile?.Dispose();
            if (temporary && Directory.Exists(dataDir)) Directory.Delete(dataDir!, recursive: true);
        }

        int Play()
        {
            if (art != null) return RenderArt(saves, assets, art, language);
            return headless
                ? RunHeadless(saves, assets, width, height, script, level, timeout, captureAudio, record, perf, language, listen: playthrough != null)
                : RunWindowed(saves, assets, script, level, timeout, perf, language);
        }
    }

    // The game's data: beside the executable, or in a macOS bundle's Contents/Resources.
    private static string AssetsDirectory()
    {
        string beside = Path.Combine(AppContext.BaseDirectory, "assets");
        string bundled = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "assets"));
        return Directory.Exists(beside) || !Directory.Exists(bundled) ? beside : bundled;
    }

    // Where the earlier versions' files may sit beside the game: the executable's directory, the working
    // directory, and inside a macOS bundle both Contents/MacOS and Contents/Resources.
    private static IEnumerable<string> InstallDirectories()
    {
        string exe = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        yield return exe;
        yield return Environment.CurrentDirectory;
        if (Path.GetFileName(exe) == "MacOS") yield return Path.Combine(Path.GetDirectoryName(exe)!, "Resources");
    }

    private static GameContext Context(IRenderer renderer, SaveStore saves, string assets, IFontLoader fonts, IAudio audio,
                                       IAchievements achievements, Language? forced, Language detected)
    {
        var text = new Text(fonts, Path.Combine(assets, "fonts"), new OverlayAtlas(renderer.Atlas)) { Symbols = Native.Symbols };
        audio.Apply(saves.Settings);
        var context = new GameContext(renderer, BoardMeshes.Upload(renderer), new Ui(text), saves, audio, achievements,
            Path.Combine(assets, "levels"))
        {
            LanguageDirectory = Path.Combine(assets, "lang"),
            ForcedLanguage = forced,
            DetectedLanguage = detected,
        };
        context.ApplyLanguage();
        // Difficulties finished where Steam wasn't there to see it, or in an earlier version of the game.
        foreach (Difficulty finished in saves.Progress.Finished) achievements.Unlock(finished);
        return context;
    }

    private static string MusicPath(string assets) => Path.Combine(assets, "music", "soundtrack.ogg");

    private static IScreen FirstScreen(GameContext context, string? level) => level == null
        ? MenuScreen.AtStart(context)
        : new LevelScreen(context, Enum.Parse<Difficulty>(level[..^2], ignoreCase: true), int.Parse(level[^2..], CultureInfo.InvariantCulture));

    private static int RunHeadless(SaveStore saves, string assets, int width, int height, string? scriptText, string? level, double timeout,
                                   string? captureAudio, string? record, bool perf, Language? language, bool listen)
    {
        using IRenderer renderer = Native.Offscreen(() => (width, height));
        MenuScreen.KeySymbol = Native.KeySymbol;
        MenuScreen.KeyName = Native.KeyName;
        // Headless, the mix goes nowhere unless it is captured to a file.
        using var audio = new AudioService(MusicPath(assets), _ => null);
        GameContext context = Context(renderer, saves, assets, Native.Fonts, audio, new ScriptedAchievements(), language, Language.English);
        List<float>? captured = captureAudio != null ? [] : null;
        using FileStream? recording = record != null ? new FileStream(record, FileMode.Create, FileAccess.Write) : null;
        var samples = new List<(double UpdateMs, RenderStats Render, long Allocated)>();
        int[] gcBefore = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
        var block = new float[Mixer.Rate / 60 * 2];
        var input = new ScriptedInput();
        var frame = new Frame(context, FirstScreen(context, level));
        var script = new Script(scriptText ?? "", input) { HearsMix = listen };
        const double step = 1.0 / 60;
        double time = 0;
        while (!script.Done)
        {
            if (time > timeout)
            {
                Log.Error($"Timed out after {timeout} s");
                return 4;
            }
            script.BeforeFrame(time, frame.Screen, context);
            if (script.Error != null) break;
            if (script.Next is { } next)
            {
                frame.Show(next);
                script.Next = null;
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            frame.Run(input, step, width, height);
            if (perf) samples.Add((frame.UpdateMs, renderer.Stats, GC.GetAllocatedBytesForCurrentThread() - allocated));
            script.AfterFrame(renderer);
            recording?.Write(renderer.ReadPixels());
            if (captured != null || listen)
            {
                audio.Mixer.Render(block);
                captured?.AddRange(block);
                script.Heard(block);
            }
            time += step;
            if (context.QuitRequested) break;
        }
        if (perf) PerfReport(samples, gcBefore);
        if (captured != null)
        {
            Wav.Write(captureAudio!, new Wav.Clip(Mixer.Rate, 2, Wav.FromFloat(captured.ToArray())));
            Log.Info($"Sound captured: {captureAudio}");
        }
        return Outcome(script);
    }

    private static int Outcome(Script script)
    {
        if (script.Error is not { } error) return 0;
        Log.Error($"Run failed: {error}");
        return 1;
    }

    // Averages, 95th percentiles and worsts over a run's frames, skipping the first 30 (start-up, compiling).
    private static void PerfReport(List<(double UpdateMs, RenderStats Render, long Allocated)> samples, int[] gcBefore)
    {
        var frames = samples.Skip(30).ToList();
        if (frames.Count == 0) return;
        string Stat(Func<(double UpdateMs, RenderStats Render, long Allocated), double> f, string unit)
        {
            var values = frames.Select(f).OrderBy(v => v).ToList();
            return $"avg {values.Average():0.00} {unit}, p95 {values[(int) (values.Count * 0.95)]:0.00}, max {values[^1]:0.00}";
        }
        Console.WriteLine($"Frames: {frames.Count}");
        Console.WriteLine($"  update (logic, UI)   {Stat(s => s.UpdateMs, "ms")}");
        Console.WriteLine($"  render, CPU          {Stat(s => s.Render.CpuMs, "ms")}");
        Console.WriteLine($"  render, GPU          {Stat(s => s.Render.GpuMs, "ms")}");
        Console.WriteLine($"  draw calls           {Stat(s => s.Render.DrawCalls, "")}");
        Console.WriteLine($"  triangles            {Stat(s => s.Render.Triangles, "")}");
        Console.WriteLine($"  allocated per frame  {Stat(s => s.Allocated / 1024.0, "KB")}");
        Console.WriteLine($"  collections          gen0 {GC.CollectionCount(0) - gcBefore[0]}, gen1 {GC.CollectionCount(1) - gcBefore[1]}, gen2 {GC.CollectionCount(2) - gcBefore[2]}");
    }

    private static int RenderArt(SaveStore saves, string assets, string directory, Language? language)
    {
        int width = 1280, height = 720;
        using IRenderer renderer = Native.Offscreen(() => (width, height));
        using var audio = new AudioService(MusicPath(assets), _ => null);
        var text = new Text(Native.Fonts, Path.Combine(assets, "fonts"), new OverlayAtlas(renderer.Atlas));
        GameContext context = Context(renderer, saves, assets, Native.Fonts, audio, new NoAchievements(), language, Language.English);
        // A development tool: it reads the recorded solutions from the repository it is run in.
        string? root = Environment.CurrentDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "Cubicolor.slnx"))) root = Path.GetDirectoryName(root);
        if (root == null)
        {
            Console.Error.WriteLine("--art runs from within the repository");
            return 2;
        }
        string solutions = Path.Combine(root, "tests", "Cubicolor.Tests", "Fixtures", "solutions.txt");
        var art = new Art(context, text, solutions, (w, h) => (width, height) = (w, h));
        if (Environment.GetEnvironmentVariable("CUBICOLOR_ICON_VARIANTS") == "1") art.IconVariants(directory);
        else art.RenderAll(directory);
        return 0;
    }

    private static int RunWindowed(SaveStore saves, string assets, string? scriptText, string? level, double timeout, bool perf, Language? language)
    {
        Settings settings = saves.Settings;
        var (w, h) = settings.WindowSize ?? (1280, 720);
        using Desktop desktop = OperatingSystem.IsWindows() ? Desktop.Windows(w, h, assets, settings.VSync)
            : OperatingSystem.IsLinux() ? Desktop.Linux(w, h, assets, settings.VSync)
            : Desktop.Mac(w, h, assets, settings.VSync);
        IWindow window = desktop.Window;
        IRenderer renderer = desktop.Renderer;
        ScriptedInput? scripted = scriptText != null ? new ScriptedInput(desktop.Input.Poll) : null;
        IInput input = scripted ?? desktop.Input;
        Script? script = scripted != null ? new Script(scriptText!, scripted) : null;
        MenuScreen.KeyName = Native.KeyName;
        MenuScreen.KeySymbol = Native.KeySymbol;
        using var audio = new AudioService(MusicPath(assets), desktop.AudioOutput);
        using Steam? steam = script == null ? Steam.Start() : null;
        Language detected = script == null ? Languages.Choose(null, steam?.GameLanguage, desktop.PreferredLanguages()) : Language.English;
        GameContext context = Context(renderer, saves, assets, Native.Fonts, audio,
            script != null ? new ScriptedAchievements() : steam ?? (IAchievements) new NoAchievements(), language, detected);
        Log.Info($"Language: {context.Language}");
        context.ApplyDisplay = s => window.SetFullscreen(s.Fullscreen);
        context.OpenUrl = desktop.OpenUrl;
        if (settings.Fullscreen) window.SetFullscreen(true);
        // Steam's overlay draws when a frame is presented, so a still picture is presented again for it.
        bool overlay = OperatingSystem.IsWindows() ? Win32.SteamOverlayLoaded()
            : OperatingSystem.IsLinux() ? LinuxDesktop.SteamOverlayLoaded() : AppKit.SteamOverlayLoaded();
        if (overlay) Log.Info("Steam overlay: loaded, a still picture is shown again each frame");
        var frame = new Frame(context, FirstScreen(context, level)) { SkipUnchanged = true, ShowUnchangedAgain = overlay };

        var clock = Stopwatch.StartNew();
        double last = 0;
        var meter = perf ? new WindowMeter() : null;
        bool lost = false;
        while (!window.CloseRequested && !context.QuitRequested)
        {
            steam?.Tick();
            double now = clock.Elapsed.TotalSeconds;
            double seconds = Math.Min(now - last, 0.1);
            last = now;
            if (script != null)
            {
                if (script.Done || script.Error != null) break;
                if (now > timeout)
                {
                    Log.Error($"Timed out after {timeout} s");
                    return 4;
                }
                script.BeforeFrame(now, frame.Screen, context);
                if (script.Next is { } next)
                {
                    frame.Show(next);
                    script.Next = null;
                }
            }
            try
            {
                bool visible = window.IsVisible;
                // Laid out for the window as it is now. The renderer's size is the last drawn frame's: after a resize,
                // an idle menu laid out at that size would look unchanged, never be drawn anew, and take clicks
                // where the old layout had its buttons.
                var (pixelWidth, pixelHeight) = desktop.PixelSize();
                bool drawn = frame.Run(input, seconds, pixelWidth, pixelHeight, draw: visible);
                // Presenting paces a frame that was drawn (with vsync); one that was not waits here instead: a
                // still picture until the next event or a sixtieth of a second, for controllers and timers, and a
                // hidden window a tenth, which keeps the game going (a fade, a level's sounds) at next to no cost.
                if (!visible) window.WaitForEvent(0.1);
                else if (!drawn) Thread.Sleep(5);
                else if (frame.Unchanged && !frame.ShownAgain) window.WaitForEvent(1.0 / 60);
                else if (!settings.VSync) Thread.Sleep(1);
                meter?.Count(frame, visible, now);
                script?.AfterFrame(null);
            }
            catch (RendererLostException e)
            {
                // Every frame after would fail the same way.
                Log.Error($"Frame failed, and no more can be drawn: {e}");
                lost = true;
                break;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // One bad frame is logged, not fatal.
                Log.Error($"Frame failed: {e}");
            }
        }
        saves.SaveSettings();
        if (lost) return 1;
        if (script == null) return 0;
        if (window.CloseRequested && !script.Done && script.Error == null) Log.Error("Run failed: the window was closed");
        return window.CloseRequested ? 1 : Outcome(script);
    }

    // A window and what comes with it on each system: its input, a renderer drawing into it, the sound output, the
    // user's languages and the web browser.
    private sealed class Desktop(IWindow window, Func<(int Width, int Height)> pixelSize, IInput input, IRenderer renderer,
                                 Func<Mixer, IAudioOutput?> audioOutput, Func<string[]> preferredLanguages, Action<string> openUrl) : IDisposable
    {
        public IWindow Window { get; } = window;
        // What the window can show now, in pixels: what the renderer draws and the UI is laid out for.
        public Func<(int Width, int Height)> PixelSize { get; } = pixelSize;
        public IInput Input { get; } = input;
        public IRenderer Renderer { get; } = renderer;
        public Func<Mixer, IAudioOutput?> AudioOutput { get; } = audioOutput;
        public Func<string[]> PreferredLanguages { get; } = preferredLanguages;
        public Action<string> OpenUrl { get; } = openUrl;

        public static Desktop Mac(int width, int height, string assets, bool vsync)
        {
            AppKit.Start("Cubicolor");
            // A bundle has its icon from Info.plist; run straight from a build, the Dock gets it here.
            AppKit.SetIcon(Path.Combine(assets, "icon.png"));
            var window = new MacWindow(width, height, "Cubicolor");
            Func<(int, int)> size = () =>
                ((int) MathF.Round(window.Width * window.PixelDensity), (int) MathF.Round(window.Height * window.PixelDensity));
            var renderer = new MetalRenderer(window.MetalLayer, size, vsync);
            return new Desktop(window, size, new MacInput(window), renderer, CoreAudioOutput.Start, AppKit.PreferredLanguages, AppKit.OpenUrl);
        }

        public static Desktop Windows(int width, int height, string assets, bool vsync)
        {
            Win32.StartWindowed();
            var window = new Win32Window(width, height, "Cubicolor");
            Func<(int, int)> size = () => (window.PixelWidth, window.PixelHeight);
            var renderer = new D3D11Renderer(window.Handle, size, vsync);
            return new Desktop(window, size, new WindowsInput(window), renderer, WasapiOutput.Start, Win32.PreferredLanguages, Win32.OpenUrl);
        }

        public static Desktop Linux(int width, int height, string assets, bool vsync)
        {
            var window = new X11Window(width, height, "Cubicolor", Path.Combine(assets, "icon.png"));
            Func<(int, int)> size = () => (window.PixelWidth, window.PixelHeight);
            var renderer = new VulkanRenderer(window.Display, window.Handle, size, vsync);
            return new Desktop(window, size, new LinuxInput(window, new EvdevPads()), renderer, AlsaOutput.Start, LinuxDesktop.PreferredLanguages, LinuxDesktop.OpenUrl);
        }

        public void Dispose()
        {
            (Input as IDisposable)?.Dispose();
            Renderer.Dispose();
            Window.Dispose();
        }
    }

    // What a window spends: how many frames were drawn, left as they were or hidden, and the process's CPU time
    // (every thread: the game's, the audio's, Metal's) against the wall clock, logged every few seconds.
    private sealed class WindowMeter
    {
        private int _drawn, _still, _hidden;
        private double _since, _updateMs;
        private TimeSpan _cpu = Process.GetCurrentProcess().TotalProcessorTime;

        public void Count(Frame frame, bool visible, double now)
        {
            if (!visible) _hidden++;
            else if (frame.Unchanged) _still++;
            else _drawn++;
            _updateMs += frame.UpdateMs;
            if (now - _since < 5) return;
            TimeSpan cpu = Process.GetCurrentProcess().TotalProcessorTime;
            double wall = now - _since;
            int frames = _drawn + _still + _hidden;
            Log.Info(FormattableString.Invariant(
                $"Perf {frame.Screen.GetType().Name}: {_drawn / wall:0} drawn, {_still / wall:0} still, {_hidden / wall:0} hidden a second; update {_updateMs / Math.Max(1, frames):0.00} ms; CPU {(cpu - _cpu).TotalSeconds / wall * 100:0.0}%; {Environment.WorkingSet / 1048576} MB"));
            (_drawn, _still, _hidden, _updateMs, _since, _cpu) = (0, 0, 0, 0, now, cpu);
        }
    }
}
