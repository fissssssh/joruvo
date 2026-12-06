using System.IO;

namespace Joruvo.App;

/// <summary>
/// Keymap profile directory helpers. On first run the per-user directory is seeded with the sample
/// profiles copied next to the executable (<c>keymaps\*.json</c>); a custom directory is left alone.
/// </summary>
internal static class KeymapDefaults
{
    public static void EnsureSeeded(string directory, Action<string> log)
    {
        try
        {
            Directory.CreateDirectory(directory);
            if (Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly).Any())
            {
                return;
            }

            var bundled = Path.Combine(AppContext.BaseDirectory, "keymaps");
            if (!Directory.Exists(bundled))
            {
                log("keymap: no bundled profiles to seed (keymaps folder missing)");
                return;
            }

            var copied = 0;
            foreach (var source in Directory.EnumerateFiles(bundled, "*.json", SearchOption.TopDirectoryOnly))
            {
                var target = Path.Combine(directory, Path.GetFileName(source));
                if (File.Exists(target))
                {
                    continue;
                }

                File.Copy(source, target);
                copied++;
            }

            if (copied > 0)
            {
                log($"keymap: seeded {copied} profile(s) into {directory}");
            }
        }
        catch (Exception ex)
        {
            log("keymap: seeding profiles failed — " + ex.Message);
        }
    }
}
