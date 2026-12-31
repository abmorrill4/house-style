# Pester 3. guest\flare-state.ps1 against a registry key and a folder of the test's own.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $here "guest\flare-state.ps1")

Describe "Flare's state after a test that crashed" {
    $key = "HKCU\Software\HouseStyleTest-$([guid]::NewGuid().ToString('N'))"
    $path = "Registry::HKEY_CURRENT_USER" + $key.Substring(4)

    It "goes back to the recorded copy: changed values, added keys and files" {
        $folder = Join-Path $TestDrive "Flare"
        $copy = Join-Path $TestDrive "baseline"
        New-Item -ItemType Directory -Force "$path\Review", "$folder\QAT", "$folder\Chromium" | Out-Null
        Set-ItemProperty "$path\Review" TrackChanges "False"
        Set-Content "$folder\QAT\bar.xml" "clean"
        try {
            Save-FlareState $copy $key $folder
            Set-ItemProperty "$path\Review" TrackChanges "True"
            New-Item -Force "$path\PanesWpf\FlareAI.Findings" | Out-Null
            Set-Content "$folder\QAT\bar.xml" "changed"
            Set-Content "$folder\layout.xml" "added"
            Set-Content "$folder\Chromium\cache" "kept"

            Restore-FlareState $copy $key $folder

            (Get-ItemProperty "$path\Review").TrackChanges | Should Be "False"
            Test-Path "$path\PanesWpf" | Should Be $false
            Get-Content "$folder\QAT\bar.xml" | Should Be "clean"
            Test-Path "$folder\layout.xml" | Should Be $false
            Get-Content "$folder\Chromium\cache" | Should Be "kept"
        }
        finally { Remove-Item $path -Recurse -Force -ErrorAction SilentlyContinue }
    }

    It "is never guessed at: no recorded copy is an error" {
        { Restore-FlareState (Join-Path $TestDrive "none") $key (Join-Path $TestDrive "x") } | Should Throw "no recorded Flare state"
    }
}
