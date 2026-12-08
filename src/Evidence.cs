using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace AmongShieldClient;

// One JSON object per line: BepInEx/config/AmongShield/evidence.jsonl
internal static class Evidence
{
    static StreamWriter _w;
    internal static void Init(string path) => _w = new StreamWriter(path, append: true) { AutoFlush = true };
    internal static void Write(J j)
    {
        try { _w?.WriteLine(j.End()); } catch (Exception e) { Plugin.L.LogError(e); }
    }
}

internal sealed class J
{
    readonly StringBuilder _sb = new();
    public J(string ev)
    {
        _sb.Append("{\"ev\":\"").Append(ev).Append('"');
        S("time", DateTime.Now.ToString("s", CultureInfo.InvariantCulture));
        if (AmongUsClient.Instance != null) S("phase", Game.Phase()).B("host", AmongUsClient.Instance.AmHost);
    }
    J Key(string k) { _sb.Append(",\"").Append(k).Append("\":"); return this; }
    public J N(string k, double v) { Key(k); _sb.Append(v.ToString("0.###", CultureInfo.InvariantCulture)); return this; }
    public J B(string k, bool v) { Key(k); _sb.Append(v ? "true" : "false"); return this; }
    public J S(string k, string v) { Key(k); _sb.Append('"').Append(Esc(v)).Append('"'); return this; }
    public J V(string k, Vector2 v) { Key(k); _sb.Append('[').Append(v.x.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(v.y.ToString("0.##", CultureInfo.InvariantCulture)).Append(']'); return this; }
    public string End() => _sb.Append('}').ToString();
    internal static string Esc(string v) => (v ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ");
}
