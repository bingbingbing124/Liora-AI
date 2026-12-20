# Test HWND region routing via WindowFromPoint. No OS input injection or desktop capture.
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class PetRegionProbe {
    [DllImport("user32")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32")] public static extern uint GetDpiForSystem();
    [DllImport("user32")] static extern IntPtr WindowFromPoint(long xy);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    public static bool Hits(int x, int y, int app, double dpi) {
        var h = WindowFromPoint(((long)Math.Round(y*dpi)<<32) | (uint)Math.Round(x*dpi));
        GetWindowThreadProcessId(h, out uint owner);
        return owner == app;
    }
}
"@
$previous = [PetRegionProbe]::SetThreadDpiAwarenessContext(-4)
try {
    $log = Join-Path $PWD ".godot/m3-probe-$PID.log"
    $exe = (Get-Item tools/Godot/*mono_win64.exe).FullName
    $dpi = [PetRegionProbe]::GetDpiForSystem() / 96.0
    $process = Start-Process -FilePath $exe -ArgumentList '--log-file', "`"$log`"", '--', '--smoke-m3' -PassThru -WindowStyle Hidden
    $verified = $false
    $limit = [DateTime]::UtcNow.AddSeconds(42)
    while (!$process.HasExited -and [DateTime]::UtcNow -lt $limit) {
        Start-Sleep -Milliseconds 25
        if ($verified -or !(Test-Path -LiteralPath $log)) { continue }
        if (!(Select-String -Path $log -Pattern 'M3 grip:' -Quiet)) { continue }
        $head = [PetRegionProbe]::Hits(900, 319, $process.Id, $dpi)
        $left = [PetRegionProbe]::Hits(934, 343, $process.Id, $dpi)
        $right = [PetRegionProbe]::Hits(866, 343, $process.Id, $dpi)
        $gap = [PetRegionProbe]::Hits(900, 352, $process.Id, $dpi)
        $torso = [PetRegionProbe]::Hits(900, 401, $process.Id, $dpi)
        $verified = $head -and $left -and $right -and !$gap -and !$torso
    }
    Write-Output "Native pet hits head=$head left=$left right=$right gap=$gap torso=$torso"
    Get-Content -LiteralPath $log | Select-String -Pattern 'M3 |ERROR|WARNING'
    if (!$verified -or !$process.HasExited -or $process.ExitCode -ne 0) { throw 'M3 region probe failed' }
} finally {
    $null = [PetRegionProbe]::SetThreadDpiAwarenessContext($previous)
}
