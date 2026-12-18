using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Coachbots.Viewer
{
    /// <summary>
    /// The PC's microphones and speakers, and which one Windows uses by default (designer 2026-12-17: "give me a mic
    /// picker ... then i can set what mic and speakers to use myself from the game"). Voice orders go through Windows
    /// dictation and all sound goes through Unity, and both always use Windows' default device, so the picker changes
    /// that default: for everything on the PC, not only the game (the designer's choice, over the game doing its own
    /// listening). Listing uses Windows' documented device API. Switching uses IPolicyConfig, the call Windows' own
    /// sound settings use; it is not documented, so a failure is reported and never thrown.
    /// Windows only; elsewhere <see cref="Supported"/> is false and the lists are empty.
    /// </summary>
    public static class AudioDevices
    {
        public struct Device { public string Id, Name; }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        public static bool Supported => true;

        private const int Capture = 1, Render = 0, Active = 1, ClsCtxAll = 23;
        private static readonly Guid EnumeratorClass = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid EnumeratorIid = new Guid("A95664D2-9614-4F35-A746-DE8DB63617E6");
        private static readonly Guid PolicyClass = new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");
        private static readonly Guid PolicyIid = new Guid("F8679F50-850A-41CF-9C72-430F290290C8");

        [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Format; public int Id; }
        [StructLayout(LayoutKind.Explicit, Size = 24)] private struct PropVariant { [FieldOffset(0)] public short Type; [FieldOffset(8)] public IntPtr Pointer; }

        [DllImport("ole32.dll")] private static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, int context, ref Guid iid, out IntPtr obj);
        [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, int model);
        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant v);

        // COM methods are called straight off the object's table of functions (slot 0-2 are IUnknown's), which works the
        // same under Mono and IL2CPP.
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int EnumEndpoints(IntPtr self, int flow, int states, out IntPtr list);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetDefault(IntPtr self, int flow, int role, out IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetCount(IntPtr self, out int count);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetItem(IntPtr self, int index, out IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int OpenStore(IntPtr self, int access, out IntPtr store);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetId(IntPtr self, out IntPtr id);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetValue(IntPtr self, ref PropertyKey key, out PropVariant value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetDefaultEndpoint(IntPtr self, [MarshalAs(UnmanagedType.LPWStr)] string id, int role);

        private static T Method<T>(IntPtr obj, int slot) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size));

        private static int Create(Guid clsid, Guid iid, out IntPtr obj)
        {
            int hr = CoCreateInstance(ref clsid, IntPtr.Zero, ClsCtxAll, ref iid, out obj);
            if (hr == unchecked((int)0x800401F0)) { CoInitializeEx(IntPtr.Zero, 2); hr = CoCreateInstance(ref clsid, IntPtr.Zero, ClsCtxAll, ref iid, out obj); }
            return hr;
        }

        private static string IdOf(IntPtr device)
        {
            if (Method<GetId>(device, 5)(device, out IntPtr p) != 0 || p == IntPtr.Zero) return null;
            string id = Marshal.PtrToStringUni(p);
            Marshal.FreeCoTaskMem(p);
            return id;
        }

        private static string NameOf(IntPtr device)
        {
            if (Method<OpenStore>(device, 4)(device, 0, out IntPtr store) != 0 || store == IntPtr.Zero) return null;
            try
            {
                var key = new PropertyKey { Format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14 }; // the device's friendly name
                if (Method<GetValue>(store, 5)(store, ref key, out PropVariant v) != 0) return null;
                string name = v.Type == 31 && v.Pointer != IntPtr.Zero ? Marshal.PtrToStringUni(v.Pointer) : null;
                PropVariantClear(ref v);
                return name;
            }
            finally { Marshal.Release(store); }
        }

        /// <summary>The working microphones (or speakers), and which is Windows' default (-1: none). Empty when Windows won't say.</summary>
        public static List<Device> List(bool microphones, out int current)
        {
            var list = new List<Device>();
            current = -1;
            IntPtr en = IntPtr.Zero, col = IntPtr.Zero;
            try
            {
                if (Create(EnumeratorClass, EnumeratorIid, out en) != 0 || en == IntPtr.Zero) return list;
                int flow = microphones ? Capture : Render;
                string def = null;
                if (Method<GetDefault>(en, 4)(en, flow, 0, out IntPtr d) == 0 && d != IntPtr.Zero) { def = IdOf(d); Marshal.Release(d); }
                if (Method<EnumEndpoints>(en, 3)(en, flow, Active, out col) != 0 || col == IntPtr.Zero) return list;
                Method<GetCount>(col, 3)(col, out int n);
                for (int i = 0; i < n; i++)
                {
                    if (Method<GetItem>(col, 4)(col, i, out IntPtr dev) != 0 || dev == IntPtr.Zero) continue;
                    string id = IdOf(dev), name = NameOf(dev);
                    Marshal.Release(dev);
                    if (id == null) continue;
                    if (id == def) current = list.Count;
                    list.Add(new Device { Id = id, Name = string.IsNullOrEmpty(name) ? "DEVICE " + (list.Count + 1) : name });
                }
            }
            catch (Exception) { }
            finally
            {
                if (col != IntPtr.Zero) Marshal.Release(col);
                if (en != IntPtr.Zero) Marshal.Release(en);
            }
            return list;
        }

        /// <summary>Makes a device Windows' default for everything (sound, calls and all). False when Windows refuses.</summary>
        public static bool SetDefault(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            IntPtr policy = IntPtr.Zero;
            try
            {
                if (Create(PolicyClass, PolicyIid, out policy) != 0 || policy == IntPtr.Zero) return false;
                SetDefaultEndpoint set = Method<SetDefaultEndpoint>(policy, 13);
                bool ok = true;
                for (int role = 0; role < 3; role++) ok &= set(policy, id, role) == 0; // console, multimedia, communications
                return ok;
            }
            catch (Exception) { return false; }
            finally { if (policy != IntPtr.Zero) Marshal.Release(policy); }
        }
#else
        public static bool Supported => false;
        public static List<Device> List(bool microphones, out int current) { current = -1; return new List<Device>(); }
        public static bool SetDefault(string id) => false;
#endif
    }
}
