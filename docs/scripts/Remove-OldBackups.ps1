<#
  Brise nocne backup mape na Google Driveu starije od N dana.
  Pozvati na kraju nocne backup skripte, SAMO ako je backup te noci uspio.

  - Starost se gleda po mapi (vrijeme kad je mapa napravljena na Driveu), ne po datotekama:
    kopije Uploads mapa zadrzavaju staro vrijeme datoteka, pa bi `rclone delete --min-age`
    pobrisao slike i iz svjezih backupa.
  - Uvijek ostaje barem $KeepAtLeast najnovijih mapa, pa i kad backupi neko vrijeme ne uspijevaju.
  - Na Driveu `purge` mapu salje u Smece (Drive je trajno brise nakon 30 dana).

  Primjer:  .\Remove-OldBackups.ps1 -Remote "apexcrypt:" -Days 7
            .\Remove-OldBackups.ps1 -Remote "apexcrypt:" -Days 7 -DryRun
#>
param(
    [Parameter(Mandatory = $true)] [string] $Remote,   # rclone crypt remote koji pokazuje na ApexBackups, npr. "apexcrypt:"
    [int] $Days = 7,
    [int] $KeepAtLeast = 7,
    [switch] $DryRun
)

$ErrorActionPreference = 'Stop'

$json = & rclone lsjson $Remote --dirs-only --max-depth 1
if ($LASTEXITCODE -ne 0) { throw "rclone lsjson $Remote nije uspio (exit $LASTEXITCODE)" }

$dirs = @($json | ConvertFrom-Json | Sort-Object { [datetime]$_.ModTime } -Descending)
$cutoff = (Get-Date).ToUniversalTime().AddDays(-$Days)

# Najnovijih $KeepAtLeast se nikad ne dira; od ostalih brisu se one starije od $Days dana.
$toDelete = @($dirs | Select-Object -Skip $KeepAtLeast | Where-Object { ([datetime]$_.ModTime).ToUniversalTime() -lt $cutoff })

Write-Output ("Backup mapa: {0}, za brisanje: {1} (starije od {2:u})" -f $dirs.Count, $toDelete.Count, $cutoff)

foreach ($d in $toDelete) {
    $path = if ($Remote.EndsWith(':')) { "$Remote$($d.Path)" } else { "$($Remote.TrimEnd('/'))/$($d.Path)" }
    if ($DryRun) {
        Write-Output "  [dry-run] obrisao bih $($d.Path) ($($d.ModTime))"
        continue
    }
    & rclone purge $path
    if ($LASTEXITCODE -ne 0) { throw "rclone purge $path nije uspio (exit $LASTEXITCODE)" }
    Write-Output "  obrisano $($d.Path) ($($d.ModTime))"
}
