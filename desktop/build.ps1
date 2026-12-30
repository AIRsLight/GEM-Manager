param([Parameter(Mandatory=$true)][string]$OutDir)
$ErrorActionPreference='Stop'
$ref=Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8'
$compiler=Join-Path $env:ProgramFiles "dotnet/sdk/$(dotnet --version)/Roslyn/bincore/csc.dll"
if (!(Test-Path -LiteralPath $ref) -or !(Test-Path -LiteralPath $compiler)) { throw 'Requires the .NET Framework 4.8 targeting pack and C# compiler.' }
$CoreDll=Join-Path $PSScriptRoot '../build/native/Release/GEMCore.dll'
if (!(Test-Path -LiteralPath $CoreDll -PathType Leaf)) {throw 'Run the repository build.ps1 to compile and test GEMCore first.'}
$digest=(Get-FileHash -LiteralPath $CoreDll -Algorithm SHA256).Hash.ToLowerInvariant()
$generated=Join-Path $PSScriptRoot '../build/CoreDigest.g.cs'
$icon=Join-Path $PSScriptRoot '../build/GEMManager.ico'
& (Join-Path $PSScriptRoot 'BuildIcon.ps1') -OutputPath $icon
# Embed the expected SHA-256 in the manager, never load it from a sidecar at runtime.
$metadata='[assembly: System.Reflection.AssemblyVersion("17.14.1.0")]' +
    '[assembly: System.Reflection.AssemblyProduct("GEM Manager")]' +
    'namespace GEM { sealed partial class Core { const string Digest="'+$digest+'"; } }'
[IO.File]::WriteAllText($generated,$metadata)
$refs='mscorlib','System','System.Core','System.Xaml','WindowsBase','PresentationCore','PresentationFramework','System.IO.Compression','System.Web.Extensions','System.Xml','System.Runtime.Serialization','System.Data' | ForEach-Object { "/r:$ref/$_.dll" }
$dest=[IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir)).FullName
$files=@((Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs').FullName)+$generated
dotnet $compiler /noconfig /nostdlib /nologo /langversion:latest /codepage:65001 /platform:x64 /optimize+ /deterministic /target:winexe "/win32icon:$icon" "/out:$dest/GEMManager.exe" "/resource:$CoreDll,GEMCore.dll" "/resource:$PSScriptRoot/Main.xaml,Main.xaml" $refs $files
if ($LASTEXITCODE) {throw 'C# build failed'}
if ((Get-FileHash -LiteralPath $CoreDll -Algorithm SHA256).Hash -ne $digest) {throw 'GEMCore changed during the build.'}
Get-Item -LiteralPath "$dest/GEMManager.exe" | Select-Object Name,Length
