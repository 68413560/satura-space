using System.IO;
using UnityEditor;
using UnityEngine;

namespace SaturaSpace
{
    public static class SaturaPointsModule
    {
        public const string Folder = "Assets/SaturaSpace.Points";

        public static bool Added => System.Type.GetType("SaturaSpace.SaturaPoints, SaturaSpace.Points") != null;

        public static string Add()
        {
            var src = Path.GetFullPath("Packages/com.saturaspace.engine/Points~");
            if (!Directory.Exists(src)) return "the engine has no Points module at " + src;
            Directory.CreateDirectory(Folder);
            var written = 0;
            foreach (var f in Directory.GetFiles(src))
            {
                var to = Path.Combine(Folder, Path.GetFileName(f));
                if (File.Exists(to) && File.ReadAllText(to) == File.ReadAllText(f)) continue;
                File.Copy(f, to, true);
                written++;
            }
            AssetDatabase.Refresh();
            Debug.Log("[poses] the Points module is in " + Folder + " (" + written + " file(s) written): IK and support points are the game's own code, committed with it");
            return null;
        }
    }
}
