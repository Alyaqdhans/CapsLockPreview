# Draws CapsLockPreview.ico and the README images with the app's own drawing code, so they always match the app.
param([string]$Out = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$helper = @'
public static unsafe class Images
{
    static System.Drawing.Bitmap Copy(Canvas c)
    {
        using (var picture = new System.Drawing.Bitmap(c.Width, c.Height, c.Width * 4, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, (System.IntPtr)c.Pixels))
        {
            var copy = new System.Drawing.Bitmap(picture);
            c.Free();
            return copy;
        }
    }

    public static System.Drawing.Bitmap Tile(int size, bool on)
    {
        var c = new Canvas(size, size);
        Drawing.Tile(c, 0, 0, size, on);
        return Copy(c);
    }
    public static System.Drawing.Bitmap Toast(string text, bool on, bool light, bool rightToLeft, float scale)
    {
        return Copy(Drawing.Toast(text, on, light, rightToLeft, scale));
    }
}
'@
$options = New-Object CodeDom.Compiler.CompilerParameters
$options.CompilerOptions = '/unsafe /optimize+'
[void]$options.ReferencedAssemblies.Add('System.Drawing.dll')
$source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'CapsLockPreview.cs'))
Add-Type -TypeDefinition ($source + $helper) -CompilerParameters $options

function Get-Png($bitmap) {
    $stream = New-Object IO.MemoryStream
    $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png); $bitmap.Dispose()
    , $stream.ToArray()
}

$docs = Join-Path $Out 'docs'
[void](New-Item -ItemType Directory -Force $docs)

# the exe's icon
$sizes = 16, 20, 24, 28, 32, 40, 48, 64, 256
$images = foreach ($size in $sizes) { , (Get-Png ([Images]::Tile($size, $true))) }
$ico = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ico
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $w.Write([byte]($sizes[$i] % 256)); $w.Write([byte]($sizes[$i] % 256)); $w.Write([uint16]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $w.Write($image) }
[IO.File]::WriteAllBytes((Join-Path $Out 'CapsLockPreview.ico'), $ico.ToArray())

# README images, drawn at twice the size so they stay sharp
[IO.File]::WriteAllBytes("$docs\icon.png", (Get-Png ([Images]::Tile(256, $true))))
[IO.File]::WriteAllBytes("$docs\icon-off.png", (Get-Png ([Images]::Tile(256, $false))))
foreach ($light in $false, $true) {
    $theme = if ($light) { 'light' } else { 'dark' }
    [IO.File]::WriteAllBytes("$docs\toast-on-$theme.png", (Get-Png ([Images]::Toast('Caps Lock on', $true, $light, $false, 2))))
    [IO.File]::WriteAllBytes("$docs\toast-off-$theme.png", (Get-Png ([Images]::Toast('Caps Lock off', $false, $light, $false, 2))))
}
