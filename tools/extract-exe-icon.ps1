Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class IconExtractor {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern uint PrivateExtractIcons(string lpszFile, int nIconIndex, int cxIcon, int cyIcon, out IntPtr phicon, out uint piconid, uint nIcons, uint flags);
    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr hIcon);
}
"@
$exe = $args[0]
$out = $args[1]
$hIcon = [IntPtr]::Zero
$id = 0
$count = [IconExtractor]::PrivateExtractIcons($exe, 0, 256, 256, [ref]$hIcon, [ref]$id, 1, 0)
Write-Output ("extracted=" + $count + " iconId=" + $id + " hIcon=" + $hIcon)
if ($count -gt 0 -and $hIcon -ne [IntPtr]::Zero) {
    $icon = [System.Drawing.Icon]::FromHandle($hIcon)
    $bmp = $icon.ToBitmap()
    Write-Output ("bitmap=" + $bmp.Width + "x" + $bmp.Height)
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $icon.Dispose()
    [IconExtractor]::DestroyIcon($hIcon) | Out-Null
}
