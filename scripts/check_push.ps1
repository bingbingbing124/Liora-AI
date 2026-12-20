# Create an opt-in fixture; only its own HWND is eligible for this probe.
param([ValidateRange(0,100)][int]$DelayMs=0)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class LioraPushFixture {
    [DllImport("user32")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32", CharSet=CharSet.Unicode)] public static extern bool SetPropW(IntPtr h, string key, IntPtr value);
}
"@
$old = [LioraPushFixture]::SetThreadDpiAwarenessContext(-4)
$form = [Windows.Forms.Form]::new()
$log = Join-Path $PWD ('.godot/push-' + [guid]::NewGuid().ToString('N') + '.log')
try {
    $area = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $form.Text = 'Liora M4 - temporary push fixture'
    $form.StartPosition = 'Manual'
    $form.Bounds = [Drawing.Rectangle]::new([int]($area.Width * .32), [int]($area.Height * .36), 410, 280)
    $form.Show()
    $form.TopMost = $true
    $form.Refresh()
    if (![LioraPushFixture]::SetPropW($form.Handle,'Liora.PushFixture',[IntPtr]$PID)) { throw 'Fixture property' }
    $initial = $form.Bounds
    $exe = (Get-Item tools/Godot/*mono_win64.exe).FullName
    $argsLine = '--log-file "' + $log + '" -- --smoke-push=' + $form.Handle
    $process = Start-Process -FilePath $exe -ArgumentList $argsLine -PassThru -WindowStyle Hidden
    $limit = [DateTime]::UtcNow.AddSeconds(16)
    $steps = 0
    $last = $initial.Left
    while (!$process.HasExited -and [DateTime]::UtcNow -lt $limit) {
        [Windows.Forms.Application]::DoEvents()
        if ($form.Left -ne $last) { $steps++; $last = $form.Left }
        if ($form.Top -ne $initial.Top -or $form.Size -ne $initial.Size -or !$area.Contains($form.Bounds) -or
            [Math]::Abs($form.Left - $initial.Left) -gt 111) { throw 'Window left its planned path' }
        Start-Sleep -Milliseconds (5 + $DelayMs)
    }
    Get-Content -LiteralPath $log -Tail 6
    Write-Output "Fixture steps: $steps"
    if (!$process.HasExited -or $process.ExitCode -ne 0 -or $steps -lt 10 -or
        [Math]::Abs($form.Left - $initial.Left) -ne 111) { throw 'Push fixture failed' }
} finally {
    $form.Dispose()
    $null = [LioraPushFixture]::SetThreadDpiAwarenessContext($old)
}
