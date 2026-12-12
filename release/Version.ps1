param([Parameter(Mandatory)][string]$Tag)
$ErrorActionPreference = 'Stop'
if ($Tag -cnotmatch '^v(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){1,3}$') {
    throw 'Use vMAJOR.MINOR[.PATCH[.REVISION]] without leading zeroes.'
}
$parts = @($Tag.Substring(1).Split('.') | ForEach-Object { [int]$_ })
if (($parts | Measure-Object -Maximum).Maximum -gt 65535) { throw 'MSIX components cannot exceed 65535.' }
while ($parts.Count -lt 4) { $parts += 0 }
$parts -join '.'
