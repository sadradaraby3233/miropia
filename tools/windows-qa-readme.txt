Openworld NVGT desktop QA (private test build)

Extract the whole zip into a new writable folder. Do not overwrite a Miropia
or Openworld installation. This build does not migrate settings, accounts, or
worlds from the C# releases, and it is not a public installer or release.
This copy keeps its options under client/Miropia/Openworld-NVGT-Port,
separate from other copies and earlier versions.

Only for a fresh copy, create a local data key. If a used copy has lost its
key, restore the matching key instead. Open PowerShell in the
extracted folder and run these lines once. They do not print the key and will
not overwrite an existing file:

if (!(Test-Path -LiteralPath 'datakey.txt')) {
    $bytes = New-Object byte[] 32
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($bytes) } finally { $random.Dispose() }
    $hex = [Text.Encoding]::ASCII.GetBytes([BitConverter]::ToString($bytes).Replace('-', ''))
    $file = [IO.File]::Open((Join-Path (Get-Location) 'datakey.txt'), [IO.FileMode]::CreateNew)
    try { $file.Write($hex, 0, $hex.Length) } finally { $file.Dispose() }
}

Launch client/main.exe. The default client hosts its own world on loopback. Do
not also start server/server.exe on the same machine for offline play. The
private standalone executable accepts loopback connections only. Keep the
private-qa-transport.txt marker with this package. Use a
new disposable test account. The build needs a Windows playback device. From
the main menu, use Escape or the Exit item to close the client. The pinned
NVGT engine did not handle the native title-bar close during automated QA.

At spawn, Space reads the physical crafting book one tile in front of you.
Use T to read it in one hand with your other hand free. Use the arrow keys to
browse the read-only entries and Escape to close. Recipes still use two held
ingredients and T to craft. This zip contains no old keys, admin names,
account files, or configuration. Keep any locally generated key with its
corresponding disposable saves. Do not publish this private QA build.
