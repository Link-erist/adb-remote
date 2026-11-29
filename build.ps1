# Builds ADB Remote.exe with the C# compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$out = Join-Path $PSScriptRoot 'ADB Remote.exe'

# Pack a compressed copy of adb inside the .exe so it also runs on PCs without the Android tools.
$tools = "$env:LOCALAPPDATA\Android\Sdk\platform-tools"
$temp = Join-Path $env:TEMP "adb-remote-build-$PID"
New-Item -ItemType Directory -Force $temp | Out-Null
try {
    $packed = foreach ($name in 'adb.exe', 'AdbWinApi.dll', 'AdbWinUsbApi.dll', 'libwinpthread-1.dll', 'NOTICE.txt') {
        $file = Join-Path $tools $name
        if (-not (Test-Path $file)) { throw "Missing $file" }
        $bytes = [IO.File]::ReadAllBytes($file)
        $gz = Join-Path $temp "$name.gz"
        $stream = [IO.File]::Create($gz)
        $zip = New-Object IO.Compression.GZipStream($stream, [IO.Compression.CompressionLevel]::Optimal)
        $zip.Write($bytes, 0, $bytes.Length)
        $zip.Dispose()
        "/resource:$gz,$name.gz"
    }

    $icon = Join-Path $PSScriptRoot 'logo\app.ico'

    & $csc /nologo /target:winexe /optimize+ "/out:$out" "/win32icon:$icon" "/resource:$icon,app.ico" `
        /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
        $packed (Join-Path $PSScriptRoot 'src\AdbRemote.cs')

    if ($LASTEXITCODE -ne 0) { throw "Build failed." }
}
finally {
    Remove-Item -Recurse -Force $temp
}
Get-Item $out | Select-Object Name, Length
