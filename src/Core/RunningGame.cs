using System;
using Vintagestory.API.Config;

namespace VintageDoctor
{
    /// <summary>
    /// The version of the game that runs. GameVersion.ShortGameVersion is a constant: the compiler writes its value into
    /// the mod, so a doctor built with 1.22.7 said 1.22.7 in a 1.22.8 game. These are read from the game's own file.
    /// </summary>
    internal static class RunningGame
    {
        /// <summary>"1.22.8".</summary>
        public static readonly string Short = Read(nameof(GameVersion.ShortGameVersion), GameVersion.ShortGameVersion);
        /// <summary>"v1.22.8 (Stable)", as the game writes it in its logs and crash reports.</summary>
        public static readonly string Long = Read(nameof(GameVersion.LongGameVersion), GameVersion.LongGameVersion);

        static string Read(string name, string built)
        {
            try
            {
                var field = typeof(GameVersion).GetField(name);
                string now = (field == null ? null : field.IsLiteral ? field.GetRawConstantValue() : field.GetValue(null)) as string;
                return string.IsNullOrEmpty(now) ? built : now;
            }
            catch { return built; }
        }
    }
}
