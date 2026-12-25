#!/usr/bin/env pwsh
# test-stdin.ps1: an editor's buffer must come back intact through `csf --stdin <path>`.
#
#   pwsh scripts/test-stdin.ps1 -Program <csf>                      a released binary
#   pwsh scripts/test-stdin.ps1 -Program dotnet -Prefix <csf.dll>   a build from source
#
# Needs PowerShell 7. Starts csf the way an editor does (docs/editors.md): no shell, the
# buffer written as bytes to standard input, standard output read as bytes. Every comparison
# is byte for byte. What is expected is derived, not written down: the same buffer with an
# ASCII placeholder is formatted first, and the buffer under test must come out as that
# result with the placeholder replaced, so the test does not depend on how csf lays a class
# out.
#
# The cases: a buffer with characters outside ASCII (two, three and four bytes each in
# UTF-8); the same with a byte order mark, which csf drops, and with CRLF line endings, which
# csf keeps; a buffer that differs from the file on disk, under a path with a space; a
# buffer csf refuses (exit 2, nothing on standard output); through the background server
# (the first call starts it) and in csf's own process. An editor reads the answer to its
# end, so every answer must also end when csf exits: a background server that kept the
# caller's pipe open would make the editor wait for as long as the server lives. Each case
# runs twice. On Windows: in
# the caller's console, and without a console window, which is how an editor starts a
# program and where the code page of the output is the system's, not the caller's; a
# released binary is also run through `cmd /c csf ... < in > out`. On Linux and macOS: with
# the caller's locale, and with a Latin-1 one, where a program that writes "as the console
# does" loses every character Latin-1 cannot hold.
#
# Exit 0 when every case holds, 1 otherwise. Under GitHub Actions the result is also
# written as a note or an error on the run's page.
param(
    [Parameter(Mandatory = $true)][string]$Program,
    [string[]]$Prefix = @()
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0

$onWindows = [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([System.Runtime.InteropServices.OSPlatform]::Windows)
$utf8 = [System.Text.UTF8Encoding]::new($false)
if (Test-Path -LiteralPath $Program) { $Program = (Resolve-Path -LiteralPath $Program).Path }

# The folder and the file both have a space in their names.
$work = Join-Path ([System.IO.Path]::GetTempPath()) ('csf stdin test ' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
[void][System.IO.Directory]::CreateDirectory($work)
$bufferPath = Join-Path $work 'Some Buffer.cs'

$failures = [System.Collections.Generic.List[string]]::new()
$passed = 0
# How long the end of an answer may take once csf has exited, and the calls where it took longer.
$pipeWait = 15000
$unended = [System.Collections.Generic.List[string]]::new()
$timings = [System.Collections.Generic.List[string]]::new()

function Format-Hex([byte[]]$Bytes, [int]$At) {
    if ($null -eq $Bytes -or $Bytes.Length -eq 0) { return '(nothing)' }
    $from = [Math]::Max(0, $At - 6)
    $to = [Math]::Min($Bytes.Length, $At + 10)
    return (($Bytes[$from..($to - 1)] | ForEach-Object { $_.ToString('X2') }) -join ' ')
}

function Compare-Bytes([byte[]]$Expected, [byte[]]$Actual) {
    # $null when equal, otherwise where and how they differ.
    if ($null -eq $Actual) { $Actual = [byte[]]::new(0) }
    $shared = [Math]::Min($Expected.Length, $Actual.Length)
    for ($index = 0; $index -lt $shared; $index++) {
        if ($Expected[$index] -ne $Actual[$index]) {
            return "differs at byte $index of $($Expected.Length) (got $($Actual.Length)): expected $(Format-Hex $Expected $index), got $(Format-Hex $Actual $index)"
        }
    }
    if ($Expected.Length -ne $Actual.Length) {
        return "$($Actual.Length) bytes where $($Expected.Length) were expected; the first $shared are the same"
    }
    return $null
}

# How a case starts its program: with or without a console window (Windows), and what it adds to the environment.
function New-Mode([string]$How, [bool]$NoWindow = $false, [hashtable]$Environment = @{}) {
    return [pscustomobject]@{ How = $How; NoWindow = $NoWindow; Environment = $Environment }
}

function Wait-End($Task, [int]$Milliseconds) {
    # True when the stream came to its end in time. A read that failed has ended too.
    try { return $Task.Wait($Milliseconds) } catch { return $true }
}

function Invoke-Program([string]$FileName, [string[]]$ArgumentList, [string]$Arguments, [byte[]]$Stdin, $Mode) {
    $start = [System.Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $FileName
    if ($Arguments) { $start.Arguments = $Arguments } else { foreach ($argument in $ArgumentList) { $start.ArgumentList.Add($argument) } }
    foreach ($name in $Mode.Environment.Keys) { $start.Environment[$name] = $Mode.Environment[$name] }
    $start.WorkingDirectory = $work
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $Mode.NoWindow
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $process = [System.Diagnostics.Process]::Start($start)
    $output = [System.IO.MemoryStream]::new()
    $copy = $process.StandardOutput.BaseStream.CopyToAsync($output)
    $errorOutput = [System.IO.MemoryStream]::new()
    $errorCopy = $process.StandardError.BaseStream.CopyToAsync($errorOutput)
    # A program that exits without reading its input closes the pipe; its exit code is the result then.
    try {
        if ($null -ne $Stdin -and $Stdin.Length -gt 0) { $process.StandardInput.BaseStream.Write($Stdin, 0, $Stdin.Length) }
        $process.StandardInput.Close()
    }
    catch [System.IO.IOException] { }
    if (-not $process.WaitForExit(180000)) {
        $process.Kill()
        throw "no answer within three minutes: $FileName $ArgumentList $Arguments"
    }
    $process.WaitForExit()
    $watch.Stop()
    # The program has exited; what it wrote is in the pipes. Their end comes at once unless a process it
    # started still holds them. Then it does not come before that process exits: stop waiting and say so.
    $ended = (Wait-End $copy $pipeWait) -and (Wait-End $errorCopy $pipeWait)
    return [pscustomobject]@{
        ExitCode = $process.ExitCode
        Stdout   = $output.ToArray()
        Stderr   = $utf8.GetString($errorOutput.ToArray())
        Seconds  = [Math]::Round($watch.Elapsed.TotalSeconds, 2)
        Ended    = $ended
    }
}

function Invoke-Csf([string[]]$CsfArguments, [byte[]]$Stdin, $Mode) {
    $result = Invoke-Program $Program (@($Prefix) + @($CsfArguments)) $null $Stdin $Mode
    if (-not $result.Ended) { $script:unended.Add('csf ' + (($CsfArguments -join ' ').Replace($bufferPath, '<path>'))) }
    return $result
}

# The check that closes a round of cases: every answer of the round ended when csf exited.
function Complete-Round([string]$How) {
    if ($script:unended.Count -eq 0) {
        $script:passed++
        Write-Host '  ok    every answer ended when csf exited'
    }
    else {
        $why = "an answer had not ended $($pipeWait / 1000) s after csf exited: a process csf started still held the pipe, and an editor that reads to the end would wait for it. Calls: $($script:unended.Count), the first: $($script:unended[0])"
        $script:failures.Add("${How}: $why")
        Write-Host "  FAIL  $why"
    }
    $script:unended.Clear()
}

function Assert-Case([string]$Name, $Result, [int]$ExitCode, [byte[]]$Expected) {
    $why = $null
    if ($Result.ExitCode -ne $ExitCode) {
        $why = "exit $($Result.ExitCode) where $ExitCode was expected; standard error: $($Result.Stderr.Trim())"
    }
    else {
        $why = Compare-Bytes $Expected $Result.Stdout
    }
    if ($null -eq $why) {
        $script:passed++
        Write-Host "  ok    $Name ($($Result.Seconds) s)"
    }
    else {
        $script:failures.Add("${Name}: $why")
        Write-Host "  FAIL  ${Name}: $why"
    }
}

# The buffers. The placeholder stands where the characters outside ASCII go: in a comment and in a string.
$placeholder = 'PLACEHOLDER_TEXT'
$special = "na$([char]0xEF)ve caf$([char]0xE9) $([char]0x2192) $([char]0x65E5)$([char]0x672C) $([char]::ConvertFromUtf32(0x1F600))"
$template = "namespace Sample;`n`npublic static class Greeter`n{`n    // $placeholder`n    public static string Greet(){return `"$placeholder`";}`n}`n"
$asciiBuffer = $utf8.GetBytes($template)
$specialText = $template.Replace($placeholder, $special)
$specialBuffer = $utf8.GetBytes($specialText)
$brokenBuffer = $utf8.GetBytes($specialText.Replace('Greet()', 'Greet('))
$empty = [byte[]]::new(0)
$version = '(no version)'
$plain = New-Mode 'pipes'
if ($onWindows) {
    $modes = @((New-Mode "pipes, the caller's console"), (New-Mode 'pipes, no console window' $true))
}
else {
    $modes = @($plain, (New-Mode 'pipes, a Latin-1 locale' $false @{ LC_ALL = 'en_US.ISO-8859-1' }))
}

try {
    $asked = Invoke-Csf @('--version') $null $plain
    if ($asked.ExitCode -eq 0) { $version = $utf8.GetString($asked.Stdout).Trim() }

    # On disk the file holds something else: the buffer stands for it, the file is not read.
    $onDisk = $utf8.GetBytes("namespace Sample;`n`npublic static class OnDisk`n{`n}`n")
    [System.IO.File]::WriteAllBytes($bufferPath, $onDisk)

    $first = $true
    $expectedSpecial = $null
    foreach ($mode in $modes) {
        $how = $mode.How
        Write-Host "== $how"

        $baseline = Invoke-Csf @('--stdin', $bufferPath) $asciiBuffer $mode
        if ($first) { $timings.Add("first call $($baseline.Seconds) s"); $first = $false }
        $baselineText = $utf8.GetString($baseline.Stdout)
        $occurrences = ($baselineText.Length - $baselineText.Replace($placeholder, '').Length) / $placeholder.Length
        # An ASCII buffer must come back as ASCII: no byte order mark in front, nothing re-encoded.
        $beyondAscii = @($baseline.Stdout | Where-Object { $_ -ge 0x80 }).Count
        if ($baseline.ExitCode -ne 0 -or $occurrences -ne 2 -or $baselineText.Contains("`r") -or $beyondAscii -ne 0) {
            $why = "the ASCII buffer did not come back formatted and as ASCII: exit $($baseline.ExitCode), $($baseline.Stdout.Length) bytes, $beyondAscii of them outside ASCII, starting $(Format-Hex $baseline.Stdout 0); standard error: $($baseline.Stderr.Trim())"
            $failures.Add("${how}: $why")
            Write-Host "  FAIL  $why"
            Complete-Round $how
            continue
        }
        $passed++
        Write-Host "  ok    an ASCII buffer comes back formatted, as ASCII ($($baseline.Seconds) s)"
        $expectedSpecial = $utf8.GetBytes($baselineText.Replace($placeholder, $special))
        $expectedCrlf = $utf8.GetBytes($baselineText.Replace($placeholder, $special).Replace("`n", "`r`n"))

        $result = Invoke-Csf @('--stdin', $bufferPath) $specialBuffer $mode
        $timings.Add("then $($result.Seconds) s")
        Assert-Case "${how}: characters outside ASCII come back as the same bytes" $result 0 $expectedSpecial

        $withMark = [byte[]](0xEF, 0xBB, 0xBF) + $specialBuffer
        Assert-Case "${how}: a byte order mark is dropped, the text is intact" (Invoke-Csf @('--stdin', $bufferPath) $withMark $mode) 0 $expectedSpecial

        $crlfBuffer = $utf8.GetBytes($specialText.Replace("`n", "`r`n"))
        Assert-Case "${how}: a CRLF buffer comes back with CRLF on every line" (Invoke-Csf @('--stdin', $bufferPath) $crlfBuffer $mode) 0 $expectedCrlf

        Assert-Case "${how}: in csf's own process (--no-daemon)" (Invoke-Csf @('--no-daemon', '--stdin', $bufferPath) $specialBuffer $mode) 0 $expectedSpecial

        $refused = Invoke-Csf @('--stdin', $bufferPath) $brokenBuffer $mode
        Assert-Case "${how}: a buffer with a syntax error is refused with exit 2 and nothing on standard output" $refused 2 $empty
        if ($refused.ExitCode -eq 2 -and [string]::IsNullOrWhiteSpace($refused.Stderr)) {
            $failures.Add("${how}: the refusal says nothing on standard error")
            Write-Host "  FAIL  the refusal says nothing on standard error"
        }

        $diskNow = [System.IO.File]::ReadAllBytes($bufferPath)
        if ($null -ne (Compare-Bytes $onDisk $diskNow)) {
            $failures.Add("${how}: the file on disk was changed")
            Write-Host "  FAIL  the file on disk was changed"
        }
        else {
            $passed++
            Write-Host "  ok    the file on disk is untouched"
        }
        Complete-Round $how
    }

    if ($onWindows -and $null -ne $expectedSpecial -and $Prefix.Count -eq 0) {
        $inFile = Join-Path $work 'in buffer.cs'
        $outFile = Join-Path $work 'out buffer.cs'
        [System.IO.File]::WriteAllBytes($inFile, $specialBuffer)
        foreach ($mode in @((New-Mode "cmd, the caller's console"), (New-Mode 'cmd, no console window' $true))) {
            $how = $mode.How
            Write-Host "== $how"
            if (Test-Path -LiteralPath $outFile) { Remove-Item -LiteralPath $outFile }
            $line = "/d /s /c `"`"$Program`" --stdin `"$bufferPath`" < `"$inFile`" > `"$outFile`"`""
            $result = Invoke-Program $env:ComSpec $null $line $null $mode
            $written = if (Test-Path -LiteralPath $outFile) { [System.IO.File]::ReadAllBytes($outFile) } else { $empty }
            $result.Stdout = $written
            Assert-Case "${how}: csf --stdin <path> < in > out writes the same bytes" $result 0 $expectedSpecial
        }
    }
}
catch {
    $failures.Add("the test could not run: $($_.Exception.Message)")
    Write-Host "  FAIL  the test could not run: $($_.Exception.Message)"
}
finally {
    try {
        $stopped = Invoke-Csf @('daemon', '--stop') $null $plain
        Write-Host "== csf daemon --stop: exit $($stopped.ExitCode)"
    }
    catch { Write-Host "  (the background server was not stopped: $($_.Exception.Message))" }
    try { Remove-Item -LiteralPath $work -Recurse -Force } catch { Write-Host "  (left behind: $work)" }
}

$where = [System.Runtime.InteropServices.RuntimeInformation]::OSDescription
$pages = ''
if ($onWindows) {
    # For the reader of a failure: which code pages a program that writes "as the console does" would use.
    try {
        $codePage = Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Nls\CodePage'
        $pages = "; code pages: this console $([Console]::OutputEncoding.CodePage), system OEM $($codePage.OEMCP), system ANSI $($codePage.ACP)"
    }
    catch { $pages = '; code pages: not read' }
}
$took = ''
if ($timings.Count -gt 0) { $took = '; ' + (@($timings | Select-Object -First 2) -join ', ') }
$summary = "${version}: $passed checks passed, $($failures.Count) failed on $where$pages$took"
Write-Host "test-stdin: $summary"
if ($env:GITHUB_ACTIONS -eq 'true') {
    $escape = { param($text) $text.Replace('%', '%25').Replace("`r", '').Replace("`n", '%0A') }
    if ($failures.Count -eq 0) {
        Write-Host "::notice title=Standard input, as an editor sends it::$(& $escape $summary)"
    }
    else {
        Write-Host "::error title=Standard input, as an editor sends it::$(& $escape (($summary, ($failures -join "`n")) -join "`n"))"
    }
}
if ($failures.Count -ne 0) { exit 1 }
exit 0
