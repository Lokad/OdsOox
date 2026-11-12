# Development-only child-process runner shared by reference conversion and rendering.
function Invoke-ReferenceProcess {
    param(
        [string] $Executable,
        [string[]] $Arguments,
        [string] $LogPath,
        [int] $TimeoutSeconds
    )
    $start = [Diagnostics.ProcessStartInfo]::new($Executable)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.Environment['LANG'] = 'en_US.UTF-8'
    $start.Environment['TZ'] = 'UTC'
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $start
    $started = $false
    try {
        if (-not $process.Start()) { throw 'Failed to start reference tool.' }
        $started = $true
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill($true)
            $process.WaitForExit()
            Set-Content -LiteralPath $LogPath -Value ($stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()) -Encoding utf8
            throw "Reference tool timed out after $TimeoutSeconds seconds."
        }
        $text = $stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()
        Set-Content -LiteralPath $LogPath -Value $text -Encoding utf8
        if ($process.ExitCode -ne 0) { throw "Reference tool exit code $($process.ExitCode): $text" }
        return $text.Trim()
    } finally {
        if ($started -and -not $process.HasExited) { $process.Kill($true); $process.WaitForExit() }
        $process.Dispose()
    }
}
