# Fabrique dist\Helium-Setup.exe : Helium avec .NET inclus, et son desinstalleur.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot; $dist = Join-Path $root 'dist'; $app = Join-Path $root 'obj\setup\app'
$version = ([xml](Get-Content "$root\Helium.csproj")).SelectSingleNode('//Version').InnerText
New-Item -ItemType Directory -Force $dist, $app | Out-Null
Get-ChildItem $app -File | Remove-Item
# Les bibliotheques natives restent a cote de l'exe : extraites dans %TEMP%, elles pourraient etre remplacees avant un lancement administrateur.
dotnet publish "$root\Helium.csproj" -c Release -o $app --self-contained true -p:IncludeNativeLibrariesForSelfExtract=false -p:EnableCompressionInSingleFile=true -p:DebugType=none -v q -nologo
if ($LASTEXITCODE) { throw 'publication echouee' }
# aucun chemin de ce PC ne doit partir dans une version publique
$dll = Get-Item "$root\obj\Release\net8.0-windows10.0.19041.0\win-x64\Helium.dll"
$octets = [IO.File]::ReadAllBytes($dll.FullName)
foreach ($e in [Text.Encoding]::UTF8, [Text.Encoding]::Unicode) { if ($e.GetString($octets).IndexOf("\$env:USERNAME\", [StringComparison]::OrdinalIgnoreCase) -ge 0) { throw 'un chemin personnel est reste dans Helium.dll' } }
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$infos = Join-Path $root 'obj\setup\Version.cs'
Set-Content $infos "[assembly: System.Reflection.AssemblyVersion(`"$version.0`")][assembly: System.Reflection.AssemblyFileVersion(`"$version.0`")]" -Encoding utf8
$commun = '/nologo', '/target:winexe', '/optimize+', '/utf8output', '/codepage:65001', "/win32icon:$root\res\helium.ico", "/win32manifest:$PSScriptRoot\app.manifest", '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll', '/r:Microsoft.CSharp.dll', $infos, "$PSScriptRoot\Setup.cs"
& $csc "/out:$app\Uninstall.exe" /define:UNINSTALL $commun
if ($LASTEXITCODE) { throw 'compilation du desinstalleur echouee' }
if (Get-ChildItem $app -Directory) { throw 'sous-dossier inattendu dans la publication' }
$zip = Join-Path $root 'obj\setup\app.zip'
if (Test-Path $zip) { Remove-Item $zip }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($app, $zip)
& $csc "/out:$dist\Helium-Setup.exe" "/resource:$zip,app.zip" $commun
if ($LASTEXITCODE) { throw 'compilation de l''installeur echouee' }
Get-ChildItem $app, $dist | Select-Object Name, Length
