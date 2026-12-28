# Copie de secours de la clé qui signe les mises à jour, protégée par une phrase que vous seul connaissez.
#   powershell -ExecutionPolicy Bypass -File tools\Sauver-Cle.ps1 -Vers E:\cle-astrahub.json         écrit la copie (clé USB, autre disque…)
#   powershell -ExecutionPolicy Bypass -File tools\Sauver-Cle.ps1 -Restaurer E:\cle-astrahub.json    la remet sur un nouvel ordinateur
# La clé de tous les jours ne s'ouvre que sur ce Windows. Sans copie, une panne ou une réinstallation empêcherait pour toujours les
# AstraHub déjà installés de se mettre à jour. La phrase n'est écrite nulle part : perdue, la copie ne sert plus.
param([string]$Vers, [string]$Restaurer, [Security.SecureString]$Phrase)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security
$cle = if ($env:ASTRA_CLE) { $env:ASTRA_CLE } else { 'C:\AstraHub\cle-reparations\cle-privee.dpapi' }
$entropie = [Text.Encoding]::UTF8.GetBytes('AstraBlocker reparations')
$tours = 600000
function Read-Phrase([bool]$Deux) {
    if ($Phrase) { return $Phrase }
    $a = Read-Host 'Phrase secrète (12 caractères ou plus)' -AsSecureString
    if ($Deux) {
        $b = Read-Host 'La même, encore une fois' -AsSecureString
        if ([Net.NetworkCredential]::new('', $a).Password -cne [Net.NetworkCredential]::new('', $b).Password) { throw 'Les deux phrases sont différentes.' }
    }
    return $a
}
# 32 octets pour chiffrer, 32 pour détecter la moindre modification.
function Get-Cles([Security.SecureString]$P, [byte[]]$Sel, [int]$N) {
    $d = [Security.Cryptography.Rfc2898DeriveBytes]::new([Net.NetworkCredential]::new('', $P).Password, $Sel, $N, [Security.Cryptography.HashAlgorithmName]::SHA256)
    try { return , $d.GetBytes(64) } finally { $d.Dispose() }
}
function Get-Sceau([byte[]]$Cles, [byte[]]$Sel, [byte[]]$Iv, [byte[]]$Donnees) {
    $h = [Security.Cryptography.HMACSHA256]::new([byte[]]$Cles[32..63])
    try { return [Convert]::ToBase64String($h.ComputeHash([byte[]]($Sel + $Iv + $Donnees))) } finally { $h.Dispose() }
}
function New-Hasard([int]$N) { $o = [byte[]]::new($N); $r = [Security.Cryptography.RandomNumberGenerator]::Create(); try { $r.GetBytes($o) } finally { $r.Dispose() }; return , $o }

if ($Vers) {
    if (Test-Path $Vers) { throw "$Vers existe déjà : il n'est pas remplacé." }
    $secret = [Security.Cryptography.ProtectedData]::Unprotect([Convert]::FromBase64String((Get-Content $cle -Raw).Trim()), $entropie, 'CurrentUser')
    $p = Read-Phrase $true
    if ($p.Length -lt 12) { throw 'Phrase trop courte : 12 caractères au moins.' }
    $sel = New-Hasard 16; $aes = [Security.Cryptography.Aes]::Create()
    try {
        $k = Get-Cles $p $sel $tours
        $aes.Key = [byte[]]$k[0..31]; $aes.GenerateIV()
        $donnees = $aes.CreateEncryptor().TransformFinalBlock($secret, 0, $secret.Length)
        $copie = [ordered]@{ v = 1; tours = $tours; sel = [Convert]::ToBase64String($sel); iv = [Convert]::ToBase64String($aes.IV); donnees = [Convert]::ToBase64String($donnees); sceau = Get-Sceau $k $sel $aes.IV $donnees }
        [IO.File]::WriteAllText($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Vers), ($copie | ConvertTo-Json))
    } finally { [Array]::Clear($secret, 0, $secret.Length); $aes.Dispose() }
    Write-Host "Copie écrite : $Vers. Gardez-la ailleurs que sur cet ordinateur, et la phrase ailleurs que la copie."
}
elseif ($Restaurer) {
    if (Test-Path $cle) { throw 'Une clé est déjà en place : elle n''est pas remplacée.' }
    $c = Get-Content $Restaurer -Raw | ConvertFrom-Json
    if ($c.v -ne 1 -or $c.tours -lt 100000 -or $c.tours -gt 5000000) { throw 'Copie illisible.' }
    $sel = [Convert]::FromBase64String($c.sel); $iv = [Convert]::FromBase64String($c.iv); $donnees = [Convert]::FromBase64String($c.donnees)
    $k = Get-Cles (Read-Phrase $false) $sel $c.tours
    if ((Get-Sceau $k $sel $iv $donnees) -cne $c.sceau) { throw 'Mauvaise phrase, ou copie abîmée.' }
    $aes = [Security.Cryptography.Aes]::Create()
    try {
        $aes.Key = [byte[]]$k[0..31]; $aes.IV = $iv
        $secret = $aes.CreateDecryptor().TransformFinalBlock($donnees, 0, $donnees.Length)
        New-Item -ItemType Directory -Force (Split-Path $cle) | Out-Null
        [IO.File]::WriteAllText($cle, [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect($secret, $entropie, 'CurrentUser')))
        [Array]::Clear($secret, 0, $secret.Length)
    } finally { $aes.Dispose() }
    Write-Host 'Clé remise en place sur cet ordinateur.'
}
else { Write-Host 'Donnez -Vers <fichier> pour sauver la clé, ou -Restaurer <fichier> pour la remettre.' }
