$ErrorActionPreference = "Stop"
$project = Join-Path $PSScriptRoot "ToprakConnect.csproj"
$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) {
    throw ".NET 10 SDK bulunamadı. Visual Studio Installer üzerinden '.NET masaüstü geliştirme' iş yükünü ve .NET 10 SDK'yı yükleyin."
}
$version = (& dotnet --version).Trim()
if ([version]($version.Split('-')[0]) -lt [version]"10.0") {
    throw ".NET 10 SDK gerekli. Bulunan sürüm: $version"
}
& dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
if ($LASTEXITCODE -ne 0) { throw "Yayımlama başarısız oldu." }
$exe = Join-Path $PSScriptRoot "bin\Release\net10.0-windows\win-x64\publish\ToprakConnect.exe"
if (-not (Test-Path $exe)) { throw "EXE beklenen konumda bulunamadı: $exe" }
Write-Host "Başarılı: $exe" -ForegroundColor Green
