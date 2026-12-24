# Puts the source code of the bundled FFmpeg, x264 and x265 into artifacts\sources, to publish next to a release.
# The GPL asks for this. Needs Git, which also checks the contents: a commit number is a hash of everything in it.
# To update, together with get-ffmpeg.ps1: the versions are in ffmpeg\README.txt, and x264's commit is in its video output.
$ErrorActionPreference = 'Stop'
$sources = @(
    @{ Name = 'ffmpeg-9.1'; Url = 'https://github.com/FFmpeg/FFmpeg.git'; Commit = '74e4393595cf2b5857f0da925c4e0dd74ea306e5' }
    @{ Name = 'x264-0.165.3223'; Url = 'https://code.videolan.org/videolan/x264.git'; Commit = '0480cb05fa188d37ae87e8f4fd8f1aea3711f7ee' }
    # The bundled build uses this fork, not the original at bitbucket.org/multicoreware.
    @{ Name = 'x265-4.3-107'; Url = 'https://github.com/jpsdr/x265.git'; Commit = '0aa4121746654e88564d0dfa16143f60ad6eabff' }
)
$artifacts = Join-Path (Split-Path $PSScriptRoot) 'artifacts'
$readme = Join-Path $artifacts 'ffmpeg\README.txt'
foreach ($version in 'FFmpeg/commit/74e4393595', 'x264 +0\.165\.3223', 'x265 +4\.3-107-g0aa41217') {
    if (-not (Select-String -Path $readme -Pattern $version -Quiet)) { throw "The bundled FFmpeg doesn't match these sources: $version is not in its README." }
}

$target = Join-Path $artifacts 'sources'
New-Item -ItemType Directory -Force $target | Out-Null
foreach ($source in $sources) {
    $archive = Join-Path $target "$($source.Name)-source.tar.gz"
    $work = Join-Path ([IO.Path]::GetTempPath()) "cc-source-$([Guid]::NewGuid().ToString('N'))"
    try {
        git init --quiet --bare $work
        git -C $work fetch --quiet --depth 1 $source.Url $source.Commit
        if ($LASTEXITCODE -ne 0) { throw "Fetching $($source.Name) failed." }
        git -C $work archive --format=tar.gz "--prefix=$($source.Name)/" -o $archive $source.Commit
        if ($LASTEXITCODE -ne 0) { throw "Packing $($source.Name) failed." }
    }
    finally { if (Test-Path $work) { Remove-Item -Recurse -Force $work } }
    '{0}  {1:N1} MB' -f $archive, ((Get-Item $archive).Length / 1MB)
}
