param(
    [string]$Action,          # start | keys | shot | stop
    [string]$Rom = "",
    [string]$Keys = "",       # e.g. "X*5@600,ENTER,UP#800,WAIT*3@1000": key#hold_ms*repeat@delay_ms
    [string]$Out = "",
    [int]$Wait = 0          # milliseconds (start: at least 3000)
)
# Drives melonDS in the background: window off-screen and never in the foreground,
# keys sent as window messages, screenshots taken with PrintWindow.
$ErrorActionPreference = "Stop"
$Exe = if ($env:POKEDS_MELONDS) { $env:POKEDS_MELONDS } else { throw "Set POKEDS_MELONDS (path of melonDS.exe)" }
# Several emulators can run at the same time: each one is identified by POKEDS_EMU_ID
# (its PID is stored in a file), and only its own windows are driven or stopped.
$EmuId = if ($env:POKEDS_EMU_ID) { $env:POKEDS_EMU_ID } else { "default" }
$PidFile = Join-Path $env:TEMP "pokeds-emu-$EmuId.pid"

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Drawing;
using System.Runtime.InteropServices;
public static class Emu {
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }

    const uint SWP_NOSIZE = 1, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10;
    public static void Hide(IntPtr h) { SetWindowPos(h, IntPtr.Zero, -4000, 100, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE); }

    public static void Key(IntPtr h, uint vk, int holdMs, bool extended) {
        uint sc = MapVirtualKey(vk, 0);
        long down = 1 | (sc << 16) | (extended ? 1L << 24 : 0);
        long up = down | (1L << 30) | (1L << 31);
        PostMessage(h, 0x0100, (IntPtr)vk, (IntPtr)down);
        System.Threading.Thread.Sleep(holdMs);
        PostMessage(h, 0x0101, (IntPtr)vk, (IntPtr)up);
    }

    public static void Shot(IntPtr h, string path) {
        RECT r; GetClientRect(h, out r);
        using (var bmp = new Bitmap(Math.Max(1, r.R - r.L), Math.Max(1, r.B - r.T)))
        using (var g = Graphics.FromImage(bmp)) {
            IntPtr hdc = g.GetHdc();
            PrintWindow(h, hdc, 3);   // PW_CLIENTONLY | PW_RENDERFULLCONTENT
            g.ReleaseHdc(hdc);
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
    }
}
"@
[Emu]::SetProcessDPIAware() | Out-Null

function Get-OwnProcess {
    if (-not (Test-Path $PidFile)) { return $null }
    $id = [int](Get-Content $PidFile)
    return Get-Process -Id $id -ErrorAction SilentlyContinue
}

function Stop-OwnProcess {
    $p = Get-OwnProcess
    if ($p) { $p | Stop-Process -Force; $p.WaitForExit(5000) | Out-Null }
    Remove-Item $PidFile -ErrorAction SilentlyContinue
}

function Get-EmuWindow {
    $p = Get-OwnProcess
    if (-not $p -or $p.MainWindowHandle -eq 0) { throw "melonDS ($EmuId) is not running" }
    return $p.MainWindowHandle
}

$vk = @{ X = 0x58; Z = 0x5A; A = 0x41; S = 0x53; Q = 0x51; W = 0x57; ENTER = 0x0D; BACK = 0x08;
         UP = 0x26; DOWN = 0x28; LEFT = 0x25; RIGHT = 0x27 }
$extended = @('UP', 'DOWN', 'LEFT', 'RIGHT')

switch ($Action) {
    "start" {
        Stop-OwnProcess
        $fg = [Emu]::GetForegroundWindow()
        $proc = Start-Process -FilePath $Exe -ArgumentList "`"$Rom`"" -WorkingDirectory (Split-Path $Exe) -WindowStyle Minimized -PassThru
        Set-Content -Path $PidFile -Value $proc.Id
        # As soon as the window exists: move it off-screen and give the foreground back to the user.
        $h = [IntPtr]::Zero
        for ($i = 0; $i -lt 200 -and $h -eq [IntPtr]::Zero; $i++) {
            Start-Sleep -Milliseconds 50
            $proc.Refresh()
            if ($proc.MainWindowHandle -ne 0) { $h = $proc.MainWindowHandle }
        }
        if ($h -eq [IntPtr]::Zero) { throw "melonDS window not found" }
        [Emu]::Hide($h)
        Add-Type -AssemblyName System.Windows.Forms
        $sig = '[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);'
        $w = Add-Type -MemberDefinition $sig -Name W -Namespace Win -PassThru
        $w::ShowWindow($h, 4) | Out-Null   # SW_SHOWNOACTIVATE: restored (so that it is rendered) but not activated
        [Emu]::Hide($h)
        if ($fg -ne [IntPtr]::Zero) { [Emu]::SetForegroundWindow($fg) | Out-Null }
        Start-Sleep -Milliseconds ([Math]::Max($Wait, 3000))
        if ($Out) { [Emu]::Shot($h, $Out) }
    }
    "keys" {
        $h = Get-EmuWindow
        foreach ($tok in $Keys.Split(',')) {
            $delay = 400
            if ($tok -match '@(\d+)$') { $delay = [int]$Matches[1]; $tok = $tok -replace '@\d+$', '' }
            $n = 1
            if ($tok -match '\*(\d+)$') { $n = [int]$Matches[1]; $tok = $tok -replace '\*\d+$', '' }
            $hold = 100
            if ($tok -match '#(\d+)$') { $hold = [int]$Matches[1]; $tok = $tok -replace '#\d+$', '' }
            if ($tok -eq 'WAIT') { Start-Sleep -Milliseconds ($delay * $n); continue }
            for ($i = 0; $i -lt $n; $i++) { [Emu]::Key($h, [uint32]$vk[$tok], $hold, $extended -contains $tok); Start-Sleep -Milliseconds $delay }
        }
        if ($Wait) { Start-Sleep -Milliseconds $Wait }
        if ($Out) { [Emu]::Shot($h, $Out) }
    }
    "shot" { [Emu]::Shot((Get-EmuWindow), $Out) }
    "hide" { [Emu]::Hide((Get-EmuWindow)) }
    "stop" { Stop-OwnProcess }
    "stopall" { Get-Process melonDS -ErrorAction SilentlyContinue | Stop-Process -Force; Remove-Item (Join-Path $env:TEMP "pokeds-emu-*.pid") -ErrorAction SilentlyContinue }
}
