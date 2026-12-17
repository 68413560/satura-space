using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using SaturaSpace;

public static partial class MCPTestBridge
{
    const string OnPlayFile = "on-play.json";

    static string SharedSspaceDir()
    {
        var root = ProjectRoot.Replace('\\', '/');
        var cut = root.IndexOf("/Library/VP/", StringComparison.Ordinal);
        return Path.Combine(cut > 0 ? root.Substring(0, cut) : root, SspaceFolder.DirName);
    }

    static void RunOnPlayCalls()
    {
        var file = Path.Combine(SharedSspaceDir(), OnPlayFile);
        if (!File.Exists(file)) return;
        List<object> calls;
        try { calls = TiJsonParse(File.ReadAllText(file)) as List<object>; }
        catch (Exception e)
        {
            Debug.LogWarning("[OnPlay] " + file + " is not valid JSON: " + e.Message);
            return;
        }
        if (calls == null)
        {
            Debug.LogWarning("[OnPlay] " + file + " must be a list of { handle, args, player }.");
            return;
        }
        int me = SaturaHandles.PlayerIndex + 1;
        foreach (var item in calls)
        {
            if (!(item is Dictionary<string, object> call) || !call.TryGetValue("handle", out var h) || !(h is string name)) continue;
            call.TryGetValue("player", out var who);
            if (!OnPlayFor(who, me)) continue;
            var args = call.TryGetValue("args", out var a) && a is List<object> list ? list.ToArray() : Array.Empty<object>();
            Debug.Log("[OnPlay] " + name + ": " + SaturaHandles.Start(name, args));
        }
    }

    static bool OnPlayFor(object who, int me)
    {
        if (who == null) return me == 1;
        if (who is string s) return s == "all" || (s == "clones" && me > 1) || s == me.ToString();
        try { return Convert.ToInt32(who) == me; }
        catch { return false; }
    }
}
