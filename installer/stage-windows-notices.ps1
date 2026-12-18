param([Parameter(Mandatory=$true)][string]$Stage)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../src/OpenWorld.Client'
$assets = Get-Content -LiteralPath "$project/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
$deps = Get-Content -LiteralPath "$project/bin/Release/net8.0/win-x64/OpenWorld.Client.deps.json" -Raw | ConvertFrom-Json -AsHashtable
$target = Join-Path $Stage 'THIRD-PARTY'
New-Item -ItemType Directory -Path $target | Out-Null
Copy-Item -LiteralPath "$PSScriptRoot/../docs/third-party-windows.md" -Destination $target
function Copy-Notices([string]$Package, [string[]]$Files) {
    $source = $null
    foreach ($root in $assets.packageFolders.Keys) {
        $candidate = Join-Path $root $Package.ToLowerInvariant()
        if (Test-Path -LiteralPath $candidate -PathType Container) { $source = $candidate; break }
    }
    if (!$source) { throw "Restored package missing: $Package" }
    $destination = Join-Path $target ($Package -replace '/', '-')
    New-Item -ItemType Directory -Path $destination | Out-Null
    foreach ($file in $Files) {
        Copy-Item -LiteralPath (Join-Path $source $file) -Destination $destination -Recurse
    }
}
Copy-Notices 'FmodAudio/2.2.5' @('LICENSE.md')
Copy-Notices 'JoltPhysics.Native/1.0.3' @('LICENSE.MIT.txt')
Copy-Notices 'NVorbis/0.10.5' @('LICENSE')
Copy-Notices 'Refractor/0.1.0-preview.2' @('LICENSE','THIRD-PARTY-NOTICES.md','licenses')
$runtime = @($deps.libraries.Keys | Where-Object { $_ -like 'runtimepack.Microsoft.NETCore.App.Runtime.win-x64/*' })
if ($runtime.Count -ne 1) { throw 'Could not verify the .NET runtime version in the application manifest.' }
Copy-Notices ($runtime[0] -creplace '^runtimepack\.', '') @('LICENSE.TXT','THIRD-PARTY-NOTICES.TXT')
