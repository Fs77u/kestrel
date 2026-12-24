using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Kestrel
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }

    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy; public int mouseData; public uint flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)]
        public struct UNION { [FieldOffset(0)] public MOUSEINPUT m; [FieldOffset(0)] public KEYBDINPUT k; }
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public UNION u; }

        [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int Size, Flags; public IntPtr Cursor; public int X, Y; }
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO c);
        [DllImport("user32.dll", EntryPoint = "LoadCursorW")] static extern IntPtr LoadCursor(IntPtr inst, IntPtr id);
        // カーソルが「押せる」印の指になっているか
        public static bool HandCursor() { var c = new CURSORINFO { Size = Marshal.SizeOf(typeof(CURSORINFO)) }; return GetCursorInfo(ref c) && c.Cursor != IntPtr.Zero && c.Cursor == LoadCursor(IntPtr.Zero, (IntPtr)32649); }
        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] i, int size);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr c);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint c);
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
        [DllImport("user32.dll")] public static extern IntPtr GetMenu(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetSubMenu(IntPtr m, int i);
        [DllImport("user32.dll")] public static extern int GetMenuItemCount(IntPtr m);
        [DllImport("user32.dll")] public static extern uint GetMenuItemID(IntPtr m, int i);
        [DllImport("user32.dll")] public static extern uint GetMenuState(IntPtr m, uint i, uint f);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetMenuString(IntPtr m, uint i, StringBuilder s, int n, uint f);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint ms, out IntPtr r);
        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] public static extern int DwmRect(IntPtr h, int a, out RECT r, int size);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint c, uint t);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr after, string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint f);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
        public delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
        public delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, uint tid);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h, int c, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string n);
        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")] public static extern void Copy(IntPtr d, IntPtr s, UIntPtr n);
        [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint ms);

        public static string Title(IntPtr h) { var s = new StringBuilder(300); GetWindowText(h, s, 300); return s.ToString(); }
        public static string Class(IntPtr h) { var s = new StringBuilder(200); GetClassName(h, s, 200); return s.ToString(); }
        public static uint Pid(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return p; }
        static readonly System.Collections.Generic.Dictionary<uint, System.Collections.Generic.KeyValuePair<double, string>> names = new System.Collections.Generic.Dictionary<uint, System.Collections.Generic.KeyValuePair<double, string>>();
        // 影を除いた見た目どおりの窓の範囲(いま見ている画面の座標)
        public static System.Drawing.Rectangle Frame(IntPtr h) { RECT r; if (DwmRect(h, 9, out r, 16) != 0) GetWindowRect(h, out r); return System.Drawing.Rectangle.FromLTRB(r.L - Eye.Org.X, r.T - Eye.Org.Y, r.R - Eye.Org.X, r.B - Eye.Org.Y); }
        public static string ProcName(IntPtr h)
        {
            uint id = Pid(h); System.Collections.Generic.KeyValuePair<double, string> v;
            lock (names) if (names.TryGetValue(id, out v) && Eye.Now - v.Key < 5000) return v.Value;
            string n; try { using (var p = System.Diagnostics.Process.GetProcessById((int)id)) n = p.ProcessName.ToLowerInvariant(); } catch { n = ""; }
            lock (names) { if (names.Count > 500) names.Clear(); names[id] = new System.Collections.Generic.KeyValuePair<double, string>(Eye.Now, n); } return n;
        }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint f);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int t, out uint x, out uint y);
        // 窓のある画面の拡大率(%)
        public static int Zoom(IntPtr h) { try { uint x, y; return GetDpiForMonitor(MonitorFromWindow(h, 2), 0, out x, out y) == 0 ? (int)Math.Round(x / 0.96) : 100; } catch { return 100; } }
        public static bool Cloaked(IntPtr h) { int v; return DwmGetWindowAttribute(h, 14, out v, 4) == 0 && v != 0; }
    }

    // Desktop Duplication を COM の関数表から直接呼ぶ(外部ライブラリ不要)
    public unsafe class Duplicator : IDisposable
    {
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid g, out IntPtr f);
        [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr sw, uint flags, IntPtr levels, uint n, uint sdk, out IntPtr dev, out int level, out IntPtr ctx);
        [StructLayout(LayoutKind.Sequential)]
        struct TEXDESC { public uint W, H, Mip, Arr, Fmt, SampleN, SampleQ, Usage, Bind, Cpu, Misc; }
        [StructLayout(LayoutKind.Sequential)]
        struct MAPPED { public IntPtr data; public uint row, depth; }
        [StructLayout(LayoutKind.Sequential)]
        public struct FRAMEINFO { public long Present, Mouse; public uint Acc; public int Coal, Prot; public int PX, PY, PV; public uint Meta, Shape; }

        delegate int DEnum(IntPtr t, uint i, out IntPtr o);
        delegate int DQi(IntPtr t, ref Guid g, out IntPtr o);
        delegate int DDup(IntPtr t, IntPtr dev, out IntPtr o);
        delegate int DAcq(IntPtr t, uint ms, out FRAMEINFO fi, out IntPtr res);
        delegate int DRel(IntPtr t);
        delegate int DTex(IntPtr t, ref TEXDESC d, IntPtr init, out IntPtr tex);
        delegate int DMap(IntPtr t, IntPtr res, uint sub, int type, uint flags, out MAPPED m);
        delegate void DUnmap(IntPtr t, IntPtr res, uint sub);
        delegate void DCopy(IntPtr t, IntPtr dst, IntPtr src);

        static T F<T>(IntPtr o, int slot) where T : class
        {
            IntPtr vt = Marshal.ReadIntPtr(o);
            return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, slot * IntPtr.Size), typeof(T)) as T;
        }
        IntPtr dev, ctx, dup, staging;
        int w, h;
        DAcq acq; DRel rel; DMap map; DUnmap unmap; DCopy copy;
        static Guid TexId = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OUTDESC { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public RECT R; public int Attached, Rot; public IntPtr Mon; }
        delegate int DDesc(IntPtr t, out OUTDESC d);
        public Duplicator(int width, int height)
        {
            w = width; h = height;
            var gf = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
            var go = new Guid("00cddea8-939b-4b83-a340-a685226666cc");
            IntPtr fac; Check(CreateDXGIFactory1(ref gf, out fac), "factory");
            string last = "出力なし";
            for (uint a = 0; dup == IntPtr.Zero; a++)
            {
                IntPtr ad; if (F<DEnum>(fac, 12)(fac, a, out ad) != 0) break;
                IntPtr ou;
                for (uint oi = 0; dup == IntPtr.Zero && F<DEnum>(ad, 7)(ad, oi, out ou) == 0; oi++)
                {
                    OUTDESC od; if (F<DDesc>(ou, 7)(ou, out od) != 0 || od.R.L != Eye.Org.X || od.R.T != Eye.Org.Y || od.Rot > 1) { Marshal.Release(ou); continue; }
                    int lv; int hr = D3D11CreateDevice(ad, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, out dev, out lv, out ctx);
                    if (hr == 0)
                    {
                        IntPtr o1; hr = F<DQi>(ou, 0)(ou, ref go, out o1);
                        if (hr == 0) { hr = F<DDup>(o1, 22)(o1, dev, out dup); Marshal.Release(o1); }
                    }
                    if (hr != 0) { last = "0x" + hr.ToString("x"); dup = IntPtr.Zero; Free(ref ctx); Free(ref dev); }
                    Marshal.Release(ou);
                }
                Marshal.Release(ad);
            }
            Marshal.Release(fac);
            if (dup == IntPtr.Zero) throw new Exception("画面複製を開始できません: " + last);
            var d = new TEXDESC { W = (uint)w, H = (uint)h, Mip = 1, Arr = 1, Fmt = 87, SampleN = 1, Usage = 3, Cpu = 0x20000 };
            Check(F<DTex>(dev, 5)(dev, ref d, IntPtr.Zero, out staging), "staging");
            acq = F<DAcq>(dup, 8); rel = F<DRel>(dup, 14);
            map = F<DMap>(ctx, 14); unmap = F<DUnmap>(ctx, 15); copy = F<DCopy>(ctx, 47);
        }
        static void Check(int hr, string s) { if (hr != 0) throw new Exception(s + " 0x" + hr.ToString("x")); }

        // 1: 新しい画面 / 0: 変化なし / -1: 作り直しが必要
        public int Next(byte[] into, uint ms)
        {
            FRAMEINFO fi; IntPtr res;
            int hr = acq(dup, ms, out fi, out res);
            if (hr == unchecked((int)0x887A0027)) return 0;
            if (hr != 0) return -1;
            int got = 0;
            try
            {
                if (fi.Present != 0)
                {
                    IntPtr tex; Guid g = TexId;
                    if (Marshal.QueryInterface(res, ref g, out tex) == 0)
                    {
                        copy(ctx, staging, tex); Marshal.Release(tex);
                        MAPPED m;
                        if (map(ctx, staging, 0, 1, 0, out m) == 0)
                        {
                            fixed (byte* p = into)
                                for (int y = 0; y < h; y++)
                                    Native.Copy((IntPtr)(p + (long)y * w * 4), (IntPtr)((byte*)m.data + (long)y * m.row), (UIntPtr)(uint)(w * 4));
                            unmap(ctx, staging, 0); got = 1;
                        }
                    }
                }
            }
            finally { Marshal.Release(res); rel(dup); }
            return got;
        }
        static void Free(ref IntPtr p) { if (p != IntPtr.Zero) { Marshal.Release(p); p = IntPtr.Zero; } }
        public void Dispose() { Free(ref staging); Free(ref dup); Free(ref ctx); Free(ref dev); }
    }
}
