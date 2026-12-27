#Requires -Version 7.0
param([switch]$Test, [switch]$Package)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    $Version=(Get-Content VERSION -Raw).Trim()
    if($Version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$'){throw 'Expected VERSION to contain X.Y.Z'}
    $wv='.build/webview2'
    $out='dist'
    $csc="$env:windir/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    New-Item -ItemType Directory -Force $out,$wv | Out-Null

    if($Test){
        & $csc /nologo /codepage:65001 /out:.build/DeviceTests.exe /r:System.Web.Extensions.dll src\Devices.cs src\Mdns.cs src\ImageCopy.cs tests\DeviceTests.cs
        if($LASTEXITCODE){throw 'Test compilation failed'}
        & ./.build/DeviceTests.exe
        if($LASTEXITCODE){throw 'Device tests failed'}
    }

    $zip="$wv/sdk.zip"
    if(!(Test-Path $zip)){
        Invoke-WebRequest 'https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/1.0.2903.40/microsoft.web.webview2.1.0.2903.40.nupkg' -OutFile $zip
    }
    if((Get-FileHash $zip).Hash -ne 'EF128016DD1E51C59178C827ED5B8AA3322C57AFA8675D930F8109505542AD74'){
        throw 'WebView2 SDK checksum mismatch. Clear .build/webview2/sdk.zip and retry.'
    }
    Expand-Archive $zip $wv -Force
    $dlls=@('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')
    $notices = @('PicoGallery', (Get-Content LICENSE -Raw), 'Microsoft WebView2 SDK',
        (Get-Content "$wv/LICENSE.txt" -Raw), (Get-Content "$wv/NOTICE.txt" -Raw)) -join "`n"
    $page = (Get-Content assets/index.html -Raw).Replace('<!--licenses-->', [Net.WebUtility]::HtmlEncode($notices))
    Set-Content .build/index.html $page -Encoding utf8

    Add-Type -AssemblyName System.Drawing
    $bitmap=[Drawing.Bitmap]::new(64,64)
    $g=[Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode='AntiAlias'
    $ink=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(16,27,33))
    $mint=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(149,240,207))
    $g.FillEllipse($ink,0,0,64,64)
    $g.DrawRectangle([Drawing.Pen]::new($mint,3),13,17,38,30)
    $g.FillEllipse($mint,21,23,8,8)
    $g.FillPolygon($mint,[Drawing.Point[]]@('17,43','27,34','32,38','41,27','48,36','48,43'))
    $icon=[Drawing.Icon]::FromHandle($bitmap.GetHicon())
    $stream=[IO.File]::Create((Join-Path (Resolve-Path $wv) 'icon.ico'))
    $icon.Save($stream);$stream.Close();$g.Dispose();$bitmap.Dispose()

    Set-Content .build\Version.cs "[assembly: System.Reflection.AssemblyVersion(`"$Version.0`")]" -Encoding ascii
    $options=@('/nologo','/target:winexe','/platform:x64','/codepage:65001','/optimize+',
        '/win32manifest:src\app.manifest',"/win32icon:$wv/icon.ico","/out:$out/PicoGallery.exe",
        '/r:System.Web.Extensions.dll','/resource:assets/devices.html,devices.html',
        '/resource:.build/index.html,index.html','/resource:src/App.config,PicoGallery.exe.config',
        "/resource:$wv/runtimes/win-x64/native/WebView2Loader.dll,WebView2Loader.dll")
    foreach($dll in $dlls){
        $options += "/r:$wv/lib/net462/$dll", "/resource:$wv/lib/net462/$dll,$dll"
    }
    & $csc @options src\Program.cs src\Gallery.cs src\Devices.cs src\Mdns.cs src\ImageCopy.cs .build\Version.cs
    if($LASTEXITCODE){throw 'Compilation failed'}
    if($Package){
        "$((Get-FileHash "$out/PicoGallery.exe").Hash.ToLowerInvariant())  PicoGallery.exe" | Set-Content "$out/PicoGallery.exe.sha256" -Encoding ascii
    }
} finally {
    Pop-Location
}
