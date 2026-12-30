param([Parameter(Mandatory=$true)][string]$OutputPath)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase

# Package the exact same vector mark used in the title bar. No runtime ICO file.
[xml]$layout=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Main.xaml') -Raw
$mark=$layout.SelectSingleNode("//*[local-name()='DrawingImage' and @*[local-name()='Key']='Mark']")
$mark.RemoveAttribute('Key','http://schemas.microsoft.com/winfx/2006/xaml')
$drawing=[Windows.Markup.XamlReader]::Parse($mark.OuterXml)
$sizes=16,20,24,32,40,48,64,96,128,256
$stream=[IO.MemoryStream]::new()
$writer=[IO.BinaryWriter]::new($stream)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset=6+16*$sizes.Count
    foreach($size in $sizes){
        $visual=[Windows.Media.DrawingVisual]::new()
        $dc=$visual.RenderOpen()
        $height=$size*$drawing.Height/$drawing.Width
        $dc.DrawImage($drawing,[Windows.Rect]::new(0,($size-$height)/2,$size,$height))
        $dc.Close()
        $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
        $bitmap.Render($visual)
        $png=[Windows.Media.Imaging.PngBitmapEncoder]::new()
        $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
        $pos=$stream.Position
        $stream.Position=$offset
        $png.Save($stream)
        $end=$stream.Position
        $stream.Position=$pos
        # ICONDIRENTRY: 0 encodes a width or height of 256.
        $writer.Write([byte]($size%256))
        $writer.Write([byte]($size%256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]($end-$offset))
        $writer.Write([uint32]$offset)
        $offset=$end
    }
    [IO.File]::WriteAllBytes($OutputPath,$stream.ToArray())
} finally {
    $writer.Dispose()
}
