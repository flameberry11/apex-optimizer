using System.Runtime.InteropServices;
using System.Windows.Interop;
using Apex.Core.Engine;
using Apex.Core.Language;
using Microsoft.Win32;

namespace Apex.App;

/// <summary>The icon beside the clock. Present only while APEX is allowed to keep running without its window.</summary>
public sealed class Tray : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Data
    {
        public int Size; public nint Window; public int Id, Flags, Message; public nint Icon; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info; public int Version; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title; public int InfoFlags; public Guid Item; public nint Balloon;
    }
    [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(int action, ref Data d);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int ExtractIconExW(string file, int index, nint large, out nint small, int count);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenuW(nint menu, int flags, nint id, string? text);
    [DllImport("user32.dll")] static extern int TrackPopupMenuEx(nint menu, int flags, int x, int y, nint window, nint area);
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Pt p);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint h);

    const int Callback = 0x8001; readonly nint _window; nint _icon; readonly int _restarted = RegisterWindowMessageW("TaskbarCreated"); bool _shown;
    readonly Action _open; readonly Func<(string Text, bool Checked, Action Run)?[]> _menu;

    /// <param name="menu">Entries built each time the menu opens; null is a separator.</param>
    public Tray(nint window, Action open, Func<(string, bool, Action)?[]> menu)
    {
        (_window, _open, _menu) = (window, open, menu); ExtractIconExW(Environment.ProcessPath!, 0, 0, out _icon, 1); HwndSource.FromHwnd(window)!.AddHook(Hook);
    }

    Data New(int flags) => new() { Size = Marshal.SizeOf<Data>(), Window = _window, Id = 1, Flags = flags, Message = Callback, Icon = _icon, Tip = "APEX Optimizer", Info = "", Title = "" };
    public bool Visible { get => _shown; set { if (value == _shown) return; var d = New(7); _shown = Shell_NotifyIconW(value ? 0 : 2, ref d) && value; } }

    public void Tell(string title, string text)
    {
        if (!_shown) return;
        var d = New(0x10); text = Lang.T(text); d.Title = Lang.T(title); d.Info = text.Length > 250 ? text[..250] : text; d.InfoFlags = 0x80 | 1; // respects quiet hours
        Shell_NotifyIconW(1, ref d);
    }

    nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == _restarted && _shown) { _shown = false; Visible = true; } // Explorer restarted and forgot every icon
        if (msg != Callback) return 0;
        handled = true;
        if ((int)l is 0x0202) _open(); // left click
        else if ((int)l is 0x0205) Menu();
        return 0;
    }

    void Menu()
    {
        var items = _menu(); var m = CreatePopupMenu();
        for (var i = 0; i < items.Length; i++) if (items[i] is { } x) AppendMenuW(m, x.Checked ? 8 : 0, i + 1, Lang.T(x.Text)); else AppendMenuW(m, 0x800, 0, null);
        GetCursorPos(out var p); SetForegroundWindow(_window); // without this the menu stays open after a click elsewhere
        var pick = TrackPopupMenuEx(m, 0x100 | 0x2 | (Lang.Arabic ? 0x8000 : 0), p.X, p.Y, _window, 0); DestroyMenu(m);
        if (pick > 0) items[pick - 1]!.Value.Run();
    }

    public void Dispose() { Visible = false; if (_icon != 0) { DestroyIcon(_icon); _icon = 0; } }
}

/// <summary>Starting with Windows, as a normal per-user startup entry that Task Manager and Settings also show.</summary>
public static class Autostart
{
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "APEX Optimizer";
    static string Command => $"\"{Environment.ProcessPath}\" --background";
    public static bool On { get { using var k = Registry.CurrentUser.OpenSubKey(Run); return k?.GetValue(Name) as string == Command; } }
    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Run); if (on) k.SetValue(Name, Command); else k.DeleteValue(Name, false);
        // A switch-off made earlier in Task Manager would win over the new entry.
        if (on) { using var a = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", true); a?.DeleteValue(Name, false); }
        Log.Write("Start with Windows: " + on);
    }
}
