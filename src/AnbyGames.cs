// C# 5 port of the companion panel's foreground game rules.
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnbyPet
{
    /// <summary>Only the focused executable is classified. No process scan, directory watcher or network lookup.</summary>
    internal static class AnbyGames
    {
        private const string GameRoot = @"D:\Game\";
        private const string Steam = GameRoot + @"steam\";
        private const string Library = Steam + @"steamapps\common\";
        private const StringComparison CI = StringComparison.OrdinalIgnoreCase;

        // Observed play clients, relative to D:\Game. Keep generic names and game-specific
        // clients inside their own directories. A store, updater or trainer is not a game.
        private static readonly HashSet<string> Clients = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"ACG\WB2\WHITE ALBUM2\WA2.exe",
            @"ACG\WB2\WHITE ALBUM2\WA2_chs.exe",
            @"Battlenet\Hearthstone\Hearthstone.exe",
            @"Battlenet\Overwatch\_retail_\Overwatch.exe",
            @"epic\2077\DroneRacingLeagueSim\DRL Simulator.exe",
            @"hong jing\game.exe",
            @"hong jing\Ra2.exe",
            @"mihayou\miHoYo Launcher\games\Genshin Impact Game\YuanShen.exe",
            @"mihayou\miHoYo Launcher\games\Star Rail Game\StarRail.exe",
            @"mihayou\miHoYo Launcher\games\ZenlessZoneZero Game\ZenlessZoneZero.exe",
            @"PlantsVsZombies\中文年度加强版完整版\PlantsVsZombies.exe",
            @"PlantsVsZombies\随机模仿者版\PlantsVsZombies.exe",
            @"PlantsVsZombies\杂交版\pvzHE\PlantsVsZombies.exe",
            @"PlantsVsZombies\杂交版\pvzHE\pvzHE-Launcher.exe",
            @"WeGame\WeGameApps\英雄联盟\Game\League of Legends.exe",
            @"WeGame\WeGameApps\英雄联盟\LeagueClient\LeagueClient.exe",
            @"WeGame\WeGameApps\英雄联盟\LeagueClient\LeagueClientUx.exe",
            @"WeGame\WeGameApps\英雄联盟\TFT\TFTTencentClient.exe",
            @"WeGame\WeGameApps\英雄联盟\TFT\TFT\Binaries\Win64\TFTTencentClient-Win64-Shipping.exe"
        };

        // Some protected clients expose their name but deny the image-path query.
        // Never match generic game, client, java, dotnet or launcher names this way.
        private static readonly HashSet<string> NameOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Hearthstone", "Overwatch", "League of Legends", "LeagueClient", "LeagueClientUx",
            "TFTTencentClient", "TFTTencentClient-Win64-Shipping", "ZenlessZoneZero", "StarRail", "YuanShen",
            "WRC7", "Frostpunk", "PBZ", "Terraria", "Stardew Valley", "StardewModdingAPI", "SlayTheSpire",
            "dontstarve_steam", "dontstarve_steam_x64", "deadcells", "deadcells_gl", "Cuphead", "Finding Paradise",
            "To the Moon", "PlantsVsZombies", "WA2_chs", "DRL Simulator", "Ra2"
        };

        private static readonly HashSet<string> SkipFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "wallpaper_engine", "Wallpaper Engine", "Steamworks Shared", "Steam Controller Configs",
            "_CommonRedist", "Redist", "DXRedist", "VCRedist", "ModTools", "LaunchUtils", "EasyAntiCheat", "BattlEye"
        };
        private static readonly HashSet<string> Helpers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "steam", "steamwebhelper", "gameoverlayui", "gameoverlayui64", "EpicWebHelper",
            "crashpad_handler", "createdump", "CheckEnv", "8za_v2", "DXSETUP", "setup", "uninstall",
            "dotNetFx40_Full_x86_x64", "dbxMotionPanel", "gaijin_downloader", "launcher", "mkxp-console",
            "TerrariaServer", "easyanticheat", "easyanticheat_eos", "BEService"
        };
        private static bool SteamClient(string file, string name)
        {
            if (!file.StartsWith(Library, CI)) return false;
            var parts = file.Substring(Library.Length).Split('\\');
            if (parts.Length < 2 || parts.Any(p => p.Length == 0 || p == "." || p == ".." || SkipFolders.Contains(p))) return false;
            if (parts.Contains("jre", StringComparer.OrdinalIgnoreCase))
                return name.Equals("java", CI) || name.Equals("javaw", CI);
            return !Helpers.Contains(name) && !name.StartsWith("UnityCrashHandler", CI)
                && !name.StartsWith("CrashReporter", CI) && !name.StartsWith("CrashSender", CI)
                && !name.StartsWith("CrashReportClient", CI) && !name.StartsWith("unins0", CI)
                && !name.StartsWith("dotNetFx", CI) && !name.StartsWith("vcredist", CI)
                && name.IndexOf("_dedicated_server", CI) < 0;
        }

        private static string Stem(string name)
        {
            return name.EndsWith(".exe", CI) ? name.Substring(0, name.Length - 4) : name;
        }
        internal static bool Matches(string process, string image, string[] extra)
        {
            if (string.IsNullOrWhiteSpace(process)) return false;
            var name = Stem(process);
            if (name.Equals("wallpaper32", CI) || name.Equals("wallpaper64", CI) || name.Equals("wallpaper_engine", CI)) return false;
            if (!string.IsNullOrEmpty(image))
            {
                var file = image.Replace('/', '\\');
                if (file.StartsWith(@"\\?\", CI)) file = file.Substring(4);
                if (!file.EndsWith(".exe", CI) || !Stem(file.Substring(file.LastIndexOf('\\') + 1)).Equals(name, CI)) return false;
                if (file.StartsWith(Steam, CI)) return SteamClient(file, name);
                if (file.StartsWith(GameRoot, CI) && Clients.Contains(file.Substring(GameRoot.Length))) return true;
            }
            else if (NameOnly.Contains(name)) return true;
            // Include the default game names even when installed outside the known roots.
            return extra.Any(item => Stem(item.Trim()).Equals(name, CI));
        }
    }
}
