using System;
using System.Collections.Generic;
using System.Diagnostics;
using Cubicolor.Utilities;

namespace Cubicolor.Platform.Linux;

// What the desktop says about the player outside the window: their languages and their web browser.
internal static class LinuxDesktop
{
    // The user's languages, most preferred first, as POSIX locales name them (de_DE): LANGUAGE's list (GNU gettext's,
    // which desktops set from their language settings), then the locale LC_ALL, LC_MESSAGES or LANG gives. C and POSIX
    // name none.
    public static string[] PreferredLanguages(Func<string, string?> env)
    {
        var tags = new List<string>();
        string? locale = NonEmpty(env("LC_ALL")) ?? NonEmpty(env("LC_MESSAGES")) ?? NonEmpty(env("LANG"));
        // GNU gettext ignores LANGUAGE when the locale is C.
        if (locale is not ("C" or "POSIX") && NonEmpty(env("LANGUAGE")) is { } list) tags.AddRange(list.Split(':'));
        if (locale != null) tags.Add(locale);
        var result = new List<string>();
        foreach (string tag in tags)
        {
            // de_DE.UTF-8@euro → de_DE
            string plain = tag.Split('.', '@')[0];
            if (plain.Length > 0 && plain is not ("C" or "POSIX") && !result.Contains(plain)) result.Add(plain);
        }
        return [.. result];

        static string? NonEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
    }

    public static string[] PreferredLanguages() => PreferredLanguages(Environment.GetEnvironmentVariable);

    // Whether Steam put its overlay into the game, as it does when it starts the game with the overlay on: it preloads
    // its renderer into every process it starts.
    public static bool SteamOverlayLoaded() => Environment.GetEnvironmentVariable("LD_PRELOAD")?.Contains("gameoverlayrenderer.so") == true;

    // The web browser through xdg-open, which every desktop has (in the Steam Runtime, Steam's own stand-in).
    public static void OpenUrl(string url)
    {
        try
        {
            var start = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            start.ArgumentList.Add(url);
            Process.Start(start)?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Warn($"Couldn't open {url}: {e.Message}");
        }
    }
}
