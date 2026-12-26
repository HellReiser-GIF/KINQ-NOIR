# Generate the owner-published, stable-only catalog from the official GitHub release API
# metadata AFTER a release has been published, and independently checked local assets.
# This script makes no network calls, authenticates to nothing, and changes no GitHub permissions.
[CmdletBinding(DefaultParameterSetName='Published')]
param(
  [Parameter(Mandatory,ParameterSetName='Published')][string]$ReleaseJsonPath,
  [Parameter(Mandatory,ParameterSetName='Published')][string]$ArchivePath,
  [Parameter(Mandatory,ParameterSetName='Published')][string]$ChecksumsPath,
  [Parameter(Mandatory,ParameterSetName='Empty')][switch]$NoStableRelease,
  [string]$OutputPath = (Join-Path $PSScriptRoot '../updates/stable-releases.json'),
  [switch]$Check
)
$ErrorActionPreference = 'Stop'
$repo = 'HellReiser-GIF/KINQ-NOIR'
$entries = @()
function Assert-Asset($asset, [string]$tag, [string]$name, [long]$limit, [string]$localPath) {
  if ($null -eq $asset -or $asset.name -cne $name -or $asset.state -cne 'uploaded' -or
      $asset.size -lt 1 -or $asset.size -gt $limit -or $asset.digest -cnotmatch '^sha256:[a-f0-9]{64}$' -or
      $asset.browser_download_url -cne "https://github.com/$repo/releases/download/$tag/$name") {
    throw "Invalid published metadata: $name"
  }
  $local = Get-Item -LiteralPath $localPath
  $hash = (Get-FileHash -LiteralPath $localPath -Algorithm SHA256).Hash.ToLowerInvariant()
  if ($local.PSIsContainer -or $local.Name -cne $name -or $local.Length -ne $asset.size -or "sha256:$hash" -cne $asset.digest) {
    throw "Verified local asset does not match GitHub metadata: $name"
  }
  return [ordered]@{ name=$name; size=[long]$asset.size; state='uploaded'; digest=$asset.digest; browser_download_url=$asset.browser_download_url }
}
if (-not $NoStableRelease) {
  $r = Get-Content -LiteralPath $ReleaseJsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
  if ($r -is [array] -or $r.draft -isnot [bool] -or $r.draft -or $r.prerelease -isnot [bool] -or $r.prerelease -or
      $r.tag_name -cnotmatch '^windows-v((0|[1-9]\d{0,3})\.(0|[1-9]\d{0,3})\.(0|[1-9]\d{0,3}))$' -or -not $r.published_at) {
    throw 'Only an actual published stable KINQ NOIR Windows release is allowed.'
  }
  $ver = $Matches[1]; $tag = $r.tag_name
  # ConvertFrom-Json can convert dates to DateTime; format as ISO-8601 explicitly.
  $published = ([datetimeoffset]$r.published_at).ToUniversalTime().ToString('o')
  $allowed = @("KINQ-NOIR-Windows-$ver-PUBLIC.zip")
  if ($ver.EndsWith('.0')) { $allowed += "KINQ-NOIR-Windows-$($ver.Substring(0,$ver.Length-2))-PUBLIC.zip" }
  $archives = @($r.assets | Where-Object { $_.name -cin $allowed })
  $sums = @($r.assets | Where-Object { $_.name -ceq 'SHA256SUMS.txt' })
  if ($archives.Count -ne 1 -or $sums.Count -ne 1) { throw 'Exactly one official ZIP and checksum manifest required.' }
  $archive = Assert-Asset $archives[0] $tag $archives[0].name (256MB) $ArchivePath
  $manifest = Assert-Asset $sums[0] $tag 'SHA256SUMS.txt' (64KB) $ChecksumsPath
  $escaped = [regex]::Escape($archive.name)
  $matches = @(Get-Content -LiteralPath $ChecksumsPath -Encoding UTF8 | Where-Object { $_ -cmatch "^[a-fA-F0-9]{64}[ \t]+\*?$escaped$" })
  if ($matches.Count -ne 1 -or $matches[0].Substring(0,64).ToLowerInvariant() -cne $archive.digest.Substring(7)) {
    throw 'SHA256SUMS entry does not match the independently verified archive.'
  }
  $entries = @([ordered]@{ tag_name=$tag; draft=$false; prerelease=$false; published_at=$published; assets=@($archive,$manifest) })
}
$json = (ConvertTo-Json -InputObject $entries -Depth 10) + "`n"
if ($Check) {
  $actual = [IO.File]::ReadAllText((Get-Item -LiteralPath $OutputPath).FullName)
  if ($actual.Replace("`r`n","`n") -cne $json.Replace("`r`n","`n")) { throw 'Static catalog is not synchronized with verified release metadata.' }
} else {
  $out = [IO.Path]::GetFullPath($OutputPath)
  [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($out)) | Out-Null
  [IO.File]::WriteAllText($out,$json,[Text.UTF8Encoding]::new($false))
  Write-Output "Verified catalog written: $out"
}
