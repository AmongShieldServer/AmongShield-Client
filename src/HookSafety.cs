using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Common;

namespace AmongShieldClient;

// IL2CPP folds identical functions into one piece of native code. Hooking such a function silently
// hooks every function that shares it. Recon's Minigame.Close(bool) shared code with asset loading
// and broke the matchmaker login. So every hook is checked before it's applied: if its native code
// is shared with any other Assembly-CSharp/Hazel method, that hook is skipped and logged.
internal static class HookSafety
{
    static Dictionary<IntPtr, int> _shareCount; // native address -> number of methods using it

    static unsafe IntPtr Ptr(MethodBase m)
    {
        try
        {
            var f = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(m);
            if (f == null) return IntPtr.Zero;
            var mi = (IntPtr)f.GetValue(null);
            return mi == IntPtr.Zero ? IntPtr.Zero : *(IntPtr*)mi;
        }
        catch { return IntPtr.Zero; }
    }

    static void ScanOnce()
    {
        if (_shareCount != null) return;
        var t0 = DateTime.Now;
        _shareCount = new Dictionary<IntPtr, int>();
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name is "Assembly-CSharp" or "Hazel" or "Assembly-CSharp-firstpass"))
        {
            Type[] types; try { types = a.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(x => x != null).ToArray(); }
            foreach (var t in types)
            {
                if (t.ContainsGenericParameters) continue;
                MethodInfo[] ms; try { ms = t.GetMethods(all); } catch { continue; }
                foreach (var m in ms)
                {
                    if (m.IsGenericMethodDefinition || m.Name.StartsWith("NativeMethodInfoPtr")) continue;
                    var p = Ptr(m);
                    if (p == IntPtr.Zero) continue;
                    _shareCount.TryGetValue(p, out var n); _shareCount[p] = n + 1;
                }
            }
        }
        Plugin.L.LogInfo($"HookSafety: scanned {_shareCount.Values.Sum()} methods in {(DateTime.Now - t0).TotalSeconds:0.0}s");
    }

    // Like Harmony.PatchAll(type), but checks each target first.
    internal static void PatchAllSafe(Harmony h, params Type[] patchClasses)
    {
        ScanOnce();
        const BindingFlags st = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var cls in patchClasses)
        foreach (var m in cls.GetMethods(st))
        {
            bool pre = m.IsDefined(typeof(HarmonyPrefix), false), post = m.IsDefined(typeof(HarmonyPostfix), false), fin = m.IsDefined(typeof(HarmonyFinalizer), false);
            if (!pre && !post && !fin) continue;
            try
            {
                var info = HarmonyMethod.Merge(HarmonyMethodExtensions.GetFromMethod(m));
                var target = info.argumentTypes != null
                    ? AccessTools.Method(info.declaringType, info.methodName, info.argumentTypes)
                    : AccessTools.Method(info.declaringType, info.methodName);
                if (target == null) { Plugin.L.LogError($"HookSafety: no target for {cls.Name}.{m.Name}"); continue; }
                var ptr = Ptr(target);
                int shared = ptr != IntPtr.Zero && _shareCount.TryGetValue(ptr, out var n) ? n : 0;
                string name = $"{target.DeclaringType?.Name}.{target.Name}";
                if (shared > 1)
                {
                    Plugin.L.LogError($"HookSafety: SKIPPED {name} (native code shared with {shared - 1} other method(s))");
                    Evidence.Write(new J("hook_skipped").S("target", name).N("sharedWith", shared - 1));
                    continue;
                }
                var hm = new HarmonyMethod(m);
                h.Patch(target, prefix: pre ? hm : null, postfix: post ? hm : null, finalizer: fin ? hm : null);
            }
            catch (Exception e) { Plugin.L.LogError($"HookSafety: {cls.Name}.{m.Name}: {e.Message}"); }
        }
    }
}
