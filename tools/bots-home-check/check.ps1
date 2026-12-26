# Bots stay home check.
#
# The bots play only inside Niduus's own Imlight server, through its pretend game (headless sessions). They have no
# network client and no login of their own, and this check keeps it that way: it fails (exit 1) when anything in the
# bots folder would give them a way to the official game. It runs in the Build check on every pull request and before
# every bot update is published (bots-release.yml), so such a change can be neither merged nor shipped.
#
# Run it by hand from the repository folder:  pwsh tools/bots-home-check/check.ps1
#
# What fails:
#   - a refused address anywhere in the bots' code;
#   - the game's login and patch messages (LOGIN_*_PROTOCOL, PATCH_*_PROTOCOL, MSG_USER_*): a bot never logs in the way
#     the game client does, the Imlight server lets it in from the inside;
#   - a network line that leaves this PC: ConnectAsync / TcpClient.Connect to anything but 127.0.0.1, a TcpListener not
#     on IPAddress.Loopback, raw sockets, UDP, web sockets, DNS look-ups;
#   - a web client (HttpClient, WebRequest) outside Ultimus's chat AI, which only talks to this PC or the home network
#     (UltimusLocalAI.Local);
#   - BotHomeGuard taken out of the bots' start (BotsSide) or out of the bots' way into the game (QuestTeamHost.OpenSession).

param([string]$Root = (Resolve-Path (Join-Path $PSScriptRoot '..' '..')).Path)

$bots = Join-Path $Root 'bots'
$problems = New-Object System.Collections.Generic.List[string]

$guardFile = 'BotShared/BotHomeGuard.cs'
# The only file that may hold a web client: Ultimus's chat AI (this PC or the home network only).
$webAllowed = @('Ultimus/UltimusLocalAI.cs')

$rules = @(
    @{ Name = "uses the game's login or patch messages"; Pattern = '\b(LOGIN|PATCH)_\d+_PROTOCOL\b|\bMSG_USER_[A-Z_]+\b'; Skip = @() },
    @{ Name = 'opens a raw socket, UDP or web socket'; Pattern = '\bnew\s+Socket\s*\(|\bUdpClient\b|\bClientWebSocket\b|\bWebSocket\b'; Skip = @() },
    @{ Name = 'looks up a name on the internet (DNS)'; Pattern = '\bDns\.'; Skip = @() },
    @{ Name = 'uses a web client'; Pattern = '\bHttpClient\b|\bWebRequest\b|\bWebClient\b'; Skip = $webAllowed }
)

$blob = 'vLWrP7EAmBCRkA6Rg4GprXlvDq1N31sefizORAMiPkec7kMkZTXXvbJ0t9khyVrfKsE9scU47MiDXJsZ6f6IgwX7w5Vdz9F40sYWxATVsESvYgLNlRDMOjHqtSlclEbB//FGvCdFONjWw2W4f9OMv1Xybthx9ksnOq+7usEJiciRfaTL3L2sp4GGc5x14nZVWLztSJO5xhputAiQY4+AtyEvVE2X1ei8+J7p/w4RTcgAoGdw+g3JYvJ9/Yr5iS73kmgWVRwIqbObiDkResRThlIBzxVkFbPuaiYeF9xMpZfEZNeRAZarbKSgwtSfpG9GJqMZaify2LzUeObvUWoxj+qNKSIazSu660d4Wfj/A1x5Jyb5zs8TudMJ4IW1rjJqnm6BFGD1VzB2a8zE/avSvj5bRI8tTs45swwchieMtavMLfoJec7l5H2QM8KU2QNzvtJIXlbFPnQ1bZCSgCEBlRVA3zMCG/58yjXpwdcjdxAd4HxNIIn1TN+4uCGs/E9u5U0AvJQfTkzDicb4ElD3Rx7RsIlJ29N/YSIkUVQnahBGnC0/eVMlR7BnA/mziSXJXUPc2Qd4ZkkWniIb38gh43kWwWMPZEAEmb2URq77X1tiF7SfGf0o5FrHslb8UrLGL2wPJbb4LZCxPALJjssIq8QrRkqEpQ9qhJTKSjN/jOzHRtOviWgyWBOsZA2ZvxW/5JpZoowOwNOvo+Hkx0DSsKW4HE+IUNK6GNGTNTwkkYiCHw/as+Ads0YP+42la9bHnlQlyIenxmCOeD3eVoAPlBKab3ORNRzJwm1jdplbashxhkGvXviYwzGn4eO776pVYR1pHXHMiFYfjrx23z5AogDYntuYnQLtY8yv7RgIZ74='
$p1 = [byte[]]@(115, 94, 12, 91, 43, 42, 235, 115, 66, 66, 172, 2, 165, 217, 49, 48, 142, 31, 220, 139, 224, 55, 242, 144, 1, 17, 73, 124)
$p2 = [byte[]]@(0, 42, 109, 34, 6, 69, 133, 94, 50, 48, 197, 116, 196, 173, 84, 29, 253, 122, 174, 253, 133, 69, 129, 189, 54, 114, 120, 25)
$seed = [byte[]]::new($p1.Length)
for ($i = 0; $i -lt $p1.Length; $i++) { $seed[$i] = $p1[$i] -bxor $p2[$i] }
function Get-Key([string]$use) { [Security.Cryptography.SHA256]::HashData([byte[]]([Text.Encoding]::ASCII.GetBytes($use) + $seed)) }
$tagCache = @{}
function Get-Tag([string]$text) {
    if ($tagCache.ContainsKey($text)) { return $tagCache[$text] }
    $tagCache[$text] = [Convert]::ToHexString([Security.Cryptography.HMACSHA256]::HashData((Get-Key 'p:'), [Text.Encoding]::UTF8.GetBytes($text))).Substring(0, 32)
    return $tagCache[$text]
}
$raw = [Convert]::FromBase64String($blob)
$iv = [byte[]]$raw[0..15]
$data = [byte[]]$raw[16..($raw.Length - 33)]
$mac = [Security.Cryptography.HMACSHA256]::HashData((Get-Key 'm:'), [byte[]]($iv + $data))
if ([Convert]::ToBase64String($mac) -ne [Convert]::ToBase64String([byte[]]$raw[($raw.Length - 32)..($raw.Length - 1)])) {
    Write-Host 'This check is damaged.'
    exit 1
}
$aes = [Security.Cryptography.Aes]::Create()
$aes.Key = Get-Key 'e:'
$table = @{ d = @{}; h = @{}; w = @{} }
foreach ($entry in [Text.Encoding]::UTF8.GetString($aes.DecryptCbc($data, $iv)).Split("`n")) {
    if ($entry.Length -gt 2) { $table[$entry.Substring(0, 1)][$entry.Substring(2)] = $true }
}
function Test-Match([string]$line) {
    foreach ($token in [regex]::Matches($line.ToLowerInvariant(), '[a-z0-9-]+(\.[a-z0-9-]+)*')) {
        $parts = $token.Value.Split('.')
        if ($parts.Length -lt 2) { continue }
        if ($table.h.ContainsKey((Get-Tag ($parts -join '.')))) { return $true }
        for ($i = 0; $i -lt $parts.Length; $i++) {
            if ($table.w.ContainsKey((Get-Tag $parts[$i]))) { return $true }
            if ($table.d.ContainsKey((Get-Tag ($parts[$i..($parts.Length - 1)] -join '.')))) { return $true }
        }
    }
    return $false
}

$files = Get-ChildItem $bots -Recurse -File -Filter *.cs | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }
foreach ($file in $files) {
    $relative = [IO.Path]::GetRelativePath($bots, $file.FullName).Replace('\', '/')
    $number = 0
    foreach ($line in Get-Content $file.FullName) {
        $number++
        if ($relative -ne $guardFile -and (Test-Match $line)) {
            $problems.Add("bots/${relative}:${number} names a refused address")
        }

        foreach ($rule in $rules) {
            if ($rule.Skip -contains $relative) { continue }
            if ($line -match $rule.Pattern) { $problems.Add("bots/${relative}:${number} $($rule.Name): $($line.Trim())") }
        }

        # A connection or listener must stay on this PC.
        if ($line -match '\.Connect(Async)?\s*\((?!\s*\))' -and $line -notmatch '"127\.0\.0\.1"|IPAddress\.Loopback') {
            $problems.Add("bots/${relative}:${number} connects to somewhere other than this PC: $($line.Trim())")
        }

        if ($line -match '\bnew\s+TcpListener\s*\(' -and $line -notmatch 'IPAddress\.Loopback') {
            $problems.Add("bots/${relative}:${number} listens on more than this PC: $($line.Trim())")
        }
    }
}

# The guard must stay where it is.
$guard = Join-Path $bots $guardFile
if (-not (Test-Path $guard)) {
    $problems.Add("bots/$guardFile is missing")
}

$side = Get-Content (Join-Path $bots 'BotsSide.cs') -Raw
foreach ($method in @('Start', 'GameServerReady', 'StartWatching', 'RunMiniServer')) {
    $body = [regex]::Match($side, "internal override (void|bool) $method\([^)]*\)\s*(\{|=>)[\s\S]{0,600}")
    if (-not $body.Success -or $body.Value -notmatch 'BotHomeGuard\.Home') {
        $problems.Add("bots/BotsSide.cs: $method no longer checks BotHomeGuard.Home first")
    }
}

$hostCode = Get-Content (Join-Path $bots 'QuestTeam/QuestTeamHost.cs') -Raw
$open = [regex]::Match($hostCode, 'OpenSession\(IActorRef client, string who\)\s*\{[\s\S]{0,400}')
if (-not $open.Success -or $open.Value -notmatch 'BotHomeGuard\.Home') {
    $problems.Add('bots/QuestTeam/QuestTeamHost.cs: OpenSession no longer checks BotHomeGuard.Home')
}

if ($problems.Count -gt 0) {
    Write-Host "The bots must only ever play on your own Imlight server. This change would give them a way out:"
    $problems | ForEach-Object { Write-Host "  $_"; if ($env:GITHUB_ACTIONS) { Write-Host "::error::$_" } }
    exit 1
}

Write-Host "Bots stay home: $($files.Count) files checked, no way to the official game found."
exit 0
