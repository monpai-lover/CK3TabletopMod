using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Tier 1 (#78): Lazy, null-safe cache for all bundled CK3 UI icons (crowns, governments, realm frames, map-mode icons)
    /// and global environment textures (CK3Tex_SnowMask / CK3Tex_CloudShadow).
    /// Missing assets (older bundles) gracefully return null so every consumer falls back to plain text.
    /// </summary>
    public static class TabletopAssets
    {
        private static readonly Dictionary<string, Texture2D> Cache = new Dictionary<string, Texture2D>(64);
        private static readonly HashSet<string> Missing = new HashSet<string>();

        private static readonly string[] CrownNames = new string[]
        {
            "CK3Icon_Crown_Barony", "CK3Icon_Crown_County", "CK3Icon_Crown_Duchy",
            "CK3Icon_Crown_Kingdom", "CK3Icon_Crown_Empire", "CK3Icon_Crown_Hegemony"
        };

        private static readonly string[] GovNames = new string[]
        {
            "CK3Icon_Gov_Tribal", "CK3Icon_Gov_Nomad", "CK3Icon_Gov_Feudal", "CK3Icon_Gov_Clan",
            "CK3Icon_Gov_Republic", "CK3Icon_Gov_Administrative", "CK3Icon_Gov_Celestial"
        };

        private static readonly string[] FrameNames = new string[]
        {
            "CK3Icon_Frame_Tribal", "CK3Icon_Frame_Nomad", "CK3Icon_Frame_Feudal", "CK3Icon_Frame_Clan",
            "CK3Icon_Frame_Republic", "CK3Icon_Frame_Administrative", "CK3Icon_Frame_Celestial"
        };

        private static readonly string[] AdminNames = new string[]
        {
            "CK3Icon_Admin_Standard", "CK3Icon_Admin_Metropolitan", "CK3Icon_Admin_Civilian", "CK3Icon_Admin_Military"
        };

        public static void Clear()
        {
            Cache.Clear();
            Missing.Clear();
        }

        public static Texture2D Texture(string assetName)
        {
            if (string.IsNullOrEmpty(assetName)) return null;

            Texture2D tex;
            if (Cache.TryGetValue(assetName, out tex)) return tex;
            if (Missing.Contains(assetName)) return null;

            TabletopStageManager stage = TabletopStageManager.Instance;
            if (stage == null || !stage.IsBundleLoaded) return null; // retry once bundle is ready

            tex = stage.LoadBundleAsset<Texture2D>(assetName);
            if (tex == null)
            {
                Missing.Add(assetName);
                return null;
            }

            Cache[assetName] = tex;
            return tex;
        }

        public static Texture2D CrownIcon(int tier)
        {
            if (tier < 0) tier = 0;
            else if (tier >= CrownNames.Length) tier = CrownNames.Length - 1;
            return Texture(CrownNames[tier]);
        }

        public static Texture2D GovIcon(int gov)
        {
            if (gov < 0 || gov >= GovNames.Length) return null;
            return Texture(GovNames[gov]);
        }

        public static Texture2D GovFrame(int gov)
        {
            if (gov < 0 || gov >= FrameNames.Length) return null;
            return Texture(FrameNames[gov]);
        }

        public static Texture2D MapModeIcon(string suffix)
        {
            return Texture("CK3Icon_Map_" + suffix);
        }

        public static Texture2D AdminIcon(int provType)
        {
            if (provType < 0 || provType >= AdminNames.Length) return null;
            return Texture(AdminNames[provType]);
        }

        public static Texture2D ActionIcon(string suffix)
        {
            Texture2D t = Texture("CK3Icon_Act_" + suffix);
            if (t != null) return t;
            return Texture("CK3Icon_Action_" + suffix);
        }

        public static Texture2D StatIcon(string statName)
        {
            return Texture("CK3Icon_Stat_" + statName);
        }

        public static Texture2D ResourceIcon(string resName)
        {
            return Texture("CK3Icon_Res_" + resName);
        }
    }
}
