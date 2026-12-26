$ErrorActionPreference = 'Stop'
$generator = Join-Path $PSScriptRoot 'windows-generate-stable-catalog.ps1'
$fixture = Join-Path $PSScriptRoot ('catalog-test-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $fixture | Out-Null
try {
  $zip = Join-Path $fixture 'KINQ-NOIR-Windows-17.2.0-PUBLIC.zip'
  $manifest = Join-Path $fixture 'SHA256SUMS.txt'
  $meta = Join-Path $fixture 'release.json'
  $output = Join-Path $fixture 'catalog.json'
  # This is deliberately a synthetic payload for hash/metadata validation, not a distributable ZIP.
  [IO.File]::WriteAllText($zip, 'test archive bytes')
  $sha = (Get-FileHash -LiteralPath $zip).Hash.ToLowerInvariant()
  [IO.File]::WriteAllText($manifest, "$sha  $([IO.Path]::GetFileName($zip))`n")
  $tag = 'windows-v17.2.0'
  function Asset($path) {
    $i=Get-Item -LiteralPath $path
    return [ordered]@{ name=$i.Name; size=$i.Length; state='uploaded'; digest=('sha256:'+(Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()); browser_download_url="https://github.com/HellReiser-GIF/KINQ-NOIR/releases/download/$tag/$($i.Name)" }
  }
  $r = [ordered]@{ tag_name=$tag; draft=$false; prerelease=$false; published_at='2026-12-26T00:00:00Z'; assets=@((Asset $zip),(Asset $manifest)) }
  function SaveMeta { ConvertTo-Json -InputObject $r -Depth 10 | Set-Content -LiteralPath $meta -Encoding utf8 }
  function Generate { & $generator -ReleaseJsonPath $meta -ArchivePath $zip -ChecksumsPath $manifest -OutputPath $output }
  function MustReject([scriptblock]$action) { try { & $action } catch { return }; throw 'Invalid fixture was accepted.' }
  & $generator -NoStableRelease -OutputPath $output
  & $generator -NoStableRelease -OutputPath $output -Check
  SaveMeta; Generate
  & $generator -ReleaseJsonPath $meta -ArchivePath $zip -ChecksumsPath $manifest -OutputPath $output -Check
  $catalog = Get-Content -LiteralPath $output -Raw | ConvertFrom-Json
  if ($catalog.tag_name -cne $tag -or $catalog.assets[0].digest -cne "sha256:$sha") { throw 'Wrong fixture generated.' }
  $r.draft=$true; SaveMeta; MustReject { Generate }; $r.draft=$false
  $r.prerelease=$true; SaveMeta; MustReject { Generate }; $r.prerelease=$false
  $old=$r.assets[0].browser_download_url; $r.assets[0].browser_download_url='https://evil.example/zip'; SaveMeta; MustReject { Generate }; $r.assets[0].browser_download_url=$old
  $old=$r.assets[0].digest; $r.assets[0].digest='sha256:' + ('0'*64); SaveMeta; MustReject { Generate }; $r.assets[0].digest=$old
  SaveMeta; [IO.File]::AppendAllText($zip,'tamper'); MustReject { Generate }
  Write-Output 'Static catalog generator fixtures passed.'
} finally {
  # Delete only the known disposable fixture directory; verify it is a child of qa.
  $resolved = (Resolve-Path -LiteralPath $fixture).Path
  $base = (Resolve-Path -LiteralPath $PSScriptRoot).Path.TrimEnd('\') + '\'
  if ($resolved.StartsWith($base,[StringComparison]::OrdinalIgnoreCase) -and (Split-Path -Leaf $resolved) -match '^catalog-test-[a-f0-9]{32}$') {
    Remove-Item -LiteralPath $resolved -Recurse -Force
  }
}
