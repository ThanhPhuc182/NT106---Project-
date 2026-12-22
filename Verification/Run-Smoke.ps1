param([switch]$KeepArtifacts)

$ErrorActionPreference = 'Stop'
$base = Split-Path -Parent $PSScriptRoot
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$msbuild = & $vswhere -latest -products '*' -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (!$msbuild) { throw 'Cần Visual Studio với MSBuild và .NET Framework 4.7.2 Developer Pack.' }
& $msbuild (Join-Path $base 'QuanLyHieuThuoc.slnx') /nologo /v:minimal
if ($LASTEXITCODE -ne 0) { throw 'Build thất bại.' }

$csc = Join-Path (Split-Path -Parent $msbuild) 'Roslyn\csc.exe'
$directory = Join-Path $PSScriptRoot ('smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $directory | Out-Null
try {
    $files = @(
        'SharedModels\bin\Debug\Pharmacy.Shared.dll',
        'SharedModels\bin\Debug\Newtonsoft.Json.dll',
        'PharmacyServer\bin\Debug\Pharmacy.Server.exe',
        'DoAn\bin\Debug\Pharmacy.Client.exe',
        'DoAn\bin\Debug\AntdUI.dll',
        'DoAn\bin\Debug\PdfSharp.dll',
        'PharmacyDisplay\bin\Debug\Pharmacy.Display.exe'
    )
    foreach ($file in $files) {
        Copy-Item -LiteralPath (Join-Path $base $file) -Destination $directory
    }
    $exe = Join-Path $directory 'Smoke.exe'
    $refs = @('Pharmacy.Shared.dll','Newtonsoft.Json.dll','Pharmacy.Server.exe') |
        ForEach-Object { '/r:' + (Join-Path $directory $_) }
    & $csc /nologo /debug:pdbonly /target:exe "/out:$exe" /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.IO.Compression.dll @refs (Join-Path $PSScriptRoot 'Smoke.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Không biên dịch được kiểm thử.' }
    & $exe $directory
    if ($LASTEXITCODE -ne 0) { throw "Kiểm thử thất bại ($LASTEXITCODE)." }
    if ($KeepArtifacts) { Write-Output $directory }
}
finally {
    if (!$KeepArtifacts) {
        $root = (Resolve-Path -LiteralPath $PSScriptRoot).Path.TrimEnd('\') + '\'
        $target = (Resolve-Path -LiteralPath $directory).Path
        if (!$target.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) { throw 'Thư mục kiểm thử nằm ngoài vùng tạm.' }
        Remove-Item -LiteralPath $target -Recurse -Force
    }
}
