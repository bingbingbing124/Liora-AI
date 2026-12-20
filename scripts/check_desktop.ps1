# Run from the project root after dotnet build. No synthesized mouse/key events.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class DpiProbe {
    [DllImport("user32")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
"@
$old = [DpiProbe]::SetThreadDpiAwarenessContext(-4)
$form = [Windows.Forms.Form]::new()
$log = Join-Path $PWD ".godot/desktop-probe-$PID.log"
try {
    $area = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $form.Text = 'Liora M2 - temporary ledge'
    $form.ShowInTaskbar = $false
    $form.StartPosition = 'Manual'
    $form.Bounds = [Drawing.Rectangle]::new([int]($area.Width * .37), [int]($area.Height * .58), 420, 240)
    $form.Show()
    # Set this after creating the HWND; otherwise an existing maximized
    # foreground app can cover the entire test ledge.
    $form.TopMost = $true
    $form.Refresh()
    $exe = (Get-Item tools/Godot/*mono_win64.exe).FullName
    $process = Start-Process -FilePath $exe -ArgumentList '--log-file', "`"$log`"", '--', "--smoke-desktop=$($form.Handle)" -PassThru -WindowStyle Hidden
    $moved = $false
    $limit = [DateTime]::UtcNow.AddSeconds(18)
    while (!$process.HasExited -and [DateTime]::UtcNow -lt $limit) {
        [Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 20
        if (!(Test-Path $log)) { continue }
        $text = Get-Content $log -Raw
        if (!$moved -and $text -match 'Probe ready:') {
            $form.Location = [Drawing.Point]::new(($form.Left + 10), ($form.Top + 8))
            $moved = $true
        }
        if ($form.Visible -and $text -match 'Probe followed:') { $form.Close() }
    }
    Get-Content $log
    if (!$process.HasExited -or $process.ExitCode -ne 0 -or !(Select-String -Path $log -Pattern 'Probe dropped:' -Quiet)) { throw 'Desktop probe failed' }
} finally {
    $form.Dispose()
    $null = [DpiProbe]::SetThreadDpiAwarenessContext($old)
}
