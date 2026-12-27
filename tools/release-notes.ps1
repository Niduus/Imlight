# The patch notes between two points of history, one line per change, for the release's "What's new" list and the
# notes built into the app.
#
# A change that added a note file under docs/release-notes/ (see the README there) gives that note's lines, written as
# "New: Title. What it does | Where: Game Rules > What NPCs Give | Test: how to try it". Any other merged change gives
# its pull request's title, as before. Merges of a branch into another (not a pull request) give nothing.
#
#   pwsh tools/release-notes.ps1 -From v0.10.741 -To HEAD

#
# Bot updates: a change that only touches the bots folder is left out of the app's notes; -Bots lists only changes that touch
# it, from the notes in bots/bot-notes/, for the Publish bot update release.
#
#   pwsh tools/release-notes.ps1 -From bots-v3 -To HEAD -Bots
#
# Formats (-Format):
#   Lines    one line per change, "Kind: Title. Detail | Where: … | Test: … | Area: … | Highlight" (the default; the
#            notes built into the app are kept this way).
#   Release  the release page's "What's new" section: a count, the highlights, then each kind (New, Changed, Fixed) in
#            groups by area with one short line per change, the detail folded away under "More about each change", and
#            every change's full line in a hidden block that Ahziael's What's New reads.
#   Short    "Kind: Title" only, one line per change (live patches).
#
# Checking notes (-Check): every note file added or changed between -From and -To (or the -Files given) is held to the
# rules in docs/release-notes/README.md. Problems are listed and the run fails, so a pull request can't add word soup.
#
#   pwsh tools/release-notes.ps1 -Check -From origin/quality-assurance -To HEAD

param(
    [string]$From,
    [string]$To = 'HEAD',
    [switch]$Bots,
    [ValidateSet('Lines', 'Release', 'Short')][string]$Format = 'Lines',
    [switch]$Check,
    [string[]]$Files
)

$ErrorActionPreference = 'Stop'
# git writes UTF-8; read it as that on Windows too (› and accented names).
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8
# Notes are read from both folders: a bot fix that put its note in docs/release-notes still goes with the bot update.
$notesFolders = @('docs/release-notes', 'bots/bot-notes')

# The areas a note can be filed under, in the order the release lists them. "Other" is for changes with no area.
$areas = @('Ahziael app', 'AI helpers', 'Game overlay', 'Customs', 'Updates and backups', 'Speed and stability', 'Quests',
    'Battles', 'Worlds and travel', 'Shops and items', 'Pets', 'Housing', 'Other')
# Highlights shown at the top of a release, at most.
$maxHighlights = 6
# The kinds, in the order the release lists them.
$kindOrder = @('New', 'Changed', 'Fixed')

# One note file's notes: blocks split by empty lines; a block's first line is "New: Title", then lines of what it does,
# a "Where:" line and a "Test:" (or "How to test:") line (see docs/release-notes/README.md). Notes written another way
# still read cleanly: "# Heading" lines are left out, **bold** loses its stars, a "Where:" or "Test:" block on its own
# belongs to the note above it, steps under "Test:" (1. 2. 3.) are joined into one line, a "New:" with nothing after it
# gives each of its "- " lines as its own note, and any other block carries on the note above it.
function Read-NoteFile([string]$text) {
    $notes = [System.Collections.Generic.List[object]]::new()
    $kinds = '^(New|Fixed|Changed):\s*(.*)$'
    foreach ($block in (($text -replace "`r", '') -split "`n\s*`n")) {
        $lines = @($block -split "`n" | ForEach-Object { ($_ -replace '\*\*', '').Trim() } |
            Where-Object { $_ -and -not $_.StartsWith('#') -and -not $_.StartsWith('<!--') })
        if ($lines.Count -eq 0) { continue }

        # Which notes this block's lines go to.
        $targets = @()
        $rest = $lines
        if ($lines[0] -match $kinds -and -not $Matches[2]) {
            # "New:" alone, then "- " lines: one note each.
            $kind = $Matches[1]
            $rest = @(); $made = @()
            foreach ($line in ($lines | Select-Object -Skip 1)) {
                if ($line -match '^[-*]\s+(.+)$' -or $line -match '^\d+[.)]\s+(.+)$') {
                    $note = [pscustomobject]@{ Title = "${kind}: $($Matches[1])"; More = @(); Where = ''; Test = ''; Area = ''; Highlight = $false }
                    $notes.Add($note); $targets = @($note); $made += $note
                }
                elseif ($targets.Count -gt 0 -and $line -notmatch '^(Where|How to test|Test|Area|Highlight):') { $targets[0].More += $line }
                else { $rest += $line }
            }
            if ($rest.Count -eq 0) { continue }
            $targets = $made
        }
        elseif ($lines[0] -match $kinds) {
            $note = [pscustomobject]@{ Title = ($lines[0] -replace '^[-*]\s+', ''); More = @(); Where = ''; Test = ''; Area = ''; Highlight = $false }
            $notes.Add($note); $targets = @($note)
            $rest = @($lines | Select-Object -Skip 1)
        }
        elseif ($notes.Count -gt 0) {
            # "Where:", "Test:" or more words for the note above.
            $targets = @($notes[$notes.Count - 1])
        }
        else {
            $note = [pscustomobject]@{ Title = ($lines[0] -replace '^[-*]\s+', ''); More = @(); Where = ''; Test = ''; Area = ''; Highlight = $false }
            $notes.Add($note); $targets = @($note)
            $rest = @($lines | Select-Object -Skip 1)
        }

        $field = 'More'
        foreach ($line in $rest) {
            $text = $line -replace '^[-*]\s+', ''
            if ($line -match '^Area:\s*(.*)$') {
                foreach ($t in $targets) { if (-not $t.Area) { $t.Area = $Matches[1].Trim().TrimEnd('.') } }
                $field = 'More'; continue
            }
            if ($line -match '^Highlight:\s*(.*)$') {
                if ($Matches[1] -notmatch '^(no|false|0)?\s*$') { foreach ($t in $targets) { $t.Highlight = $true } }
                $field = 'More'; continue
            }
            if ($line -match '^Where:\s*(.*)$') { $field = 'Where'; $text = $Matches[1] }
            elseif ($line -match '^(How to test|Test):\s*(.*)$') { $field = 'Test'; $text = $Matches[2] }
            elseif ($field -eq 'Where') { $field = 'More' }
            if (-not $text) { continue }
            foreach ($t in $targets) {
                if ($field -eq 'More') { $t.More += $text }
                elseif ($field -eq 'Where') { if (-not $t.Where) { $t.Where = $text } }
                else { $t.Test = (($t.Test, $text) | Where-Object { $_ }) -join ' ' }
            }
        }
    }

    $out = @()
    foreach ($n in $notes) {
        $note = $n.Title.Trim().TrimEnd('.', ':')
        if ($n.More.Count -gt 0) { $note += '. ' + ($n.More -join ' ') }
        $note = $note -replace '\s\|\s', ' / '
        if ($n.Where) { $note += " | Where: $($n.Where.TrimEnd('.') -replace '\s\|\s', ' / ')" }
        if ($n.Test) { $note += " | Test: $($n.Test -replace '\s\|\s', ' / ')" }
        if ($n.Area) { $note += " | Area: $($n.Area -replace '\s\|\s', ' / ')" }
        if ($n.Highlight) { $note += ' | Highlight' }
        $out += $note
    }
    return $out
}

# Private changes never appear in any notes Ahziael shows: the bot lock, Ahziael's signal, the signed Hive Mind, the kill
# switches, Hellhound and the deprecation. Their notes stay in the repository; they are only left out here.
$privateTopics = '(?i)kill ?switch|killswitch|signed hive mind|hive mind file|hive-mind\.ahzhive|hive-mind-check|hive mind (ok|not valid)|' +
    'ahziael''?s signal|ahziael signal|ahziael-signal|home-guard|homeguard|bots locked|bot lock|lock the bots|lock out|' +
    'only ever play on your own|official game|hellhound|deprecat'

# Every rule a note is held to (docs/release-notes/README.md), for one note file's text. Gives "line|problem" strings.
function Test-NoteFile([string]$text) {
    $problems = @()
    $lineNo = 0
    $blocks = @()
    $current = $null
    foreach ($raw in (($text -replace "`r", '') -split "`n")) {
        $lineNo++
        $line = $raw.Trim()
        if (-not $line) { $current = $null; continue }
        if (-not $current) { $current = [pscustomobject]@{ Start = $lineNo; Lines = @() }; $blocks += $current }
        $current.Lines += [pscustomobject]@{ No = $lineNo; Text = $line }
    }

    $codeWords = '(?<![\w.])(m_\w+|MSG_\w+|\w+\(\)|\w+\.(cs|csproj|json|ini|xml|ps1|py|yml|dll)\b)|\[[A-Z][A-Za-z ]+\]|(?<!\w)#\d+\b|\b\w+/\w+/\w+'
    foreach ($block in $blocks) {
        $first = $block.Lines[0]
        if ($first.Text.StartsWith('<!--')) { continue }
        if ($first.Text -notmatch '^(New|Fixed|Changed):\s*(.*)$') {
            $problems += "$($first.No)|Start each note with New:, Fixed: or Changed: and a short title, such as ""Fixed: The Bazaar Sell button sells again"". Split notes with one empty line."
            continue
        }

        $title = $Matches[2].Trim()
        if (-not $title) { $problems += "$($first.No)|The note has no title after ""$($Matches[1]):""." }
        elseif ($title.Length -gt 80) { $problems += "$($first.No)|The title is $($title.Length) characters; keep it to 80 or fewer, one short line a player reads at a glance." }
        if ($title -match '\.\s+\S') { $problems += "$($first.No)|The title is more than one sentence; put the rest on the next line." }

        $area = $null; $detail = @(); $test = ''; $where = ''
        foreach ($l in ($block.Lines | Select-Object -Skip 1)) {
            $t = $l.Text
            if ($t -match '^(#|[-*]\s|\d+[.)]\s)' -or $t.Contains('**')) {
                $problems += "$($l.No)|No headings, bullet lists, numbered steps or bold: write plain sentences."
                continue
            }
            if ($t -match '^(New|Fixed|Changed):') { $problems += "$($l.No)|A new note needs an empty line before it."; continue }
            if ($t -match '^Area:\s*(.*)$') {
                if ($area) { $problems += "$($l.No)|Only one Area: line per note." }
                $area = $Matches[1].Trim().TrimEnd('.')
                if ($areas -notcontains $area) { $problems += "$($l.No)|""$area"" is not an area. Use one of: $($areas -join ', ')." }
                continue
            }
            if ($t -match '^Highlight:') { continue }
            if ($t -match '^Where:\s*(.*)$') { $where = $Matches[1]; continue }
            if ($t -match '^(How to test|Test):\s*(.*)$') { $test = $Matches[2]; continue }
            $detail += $t
        }

        if (-not $area) { $problems += "$($first.No)|Add an Area: line (one of: $($areas -join ', ')) so the change is listed with the others like it." }
        $more = ($detail -join ' ').Trim()
        if ($more.Length -gt 300) { $problems += "$($first.No)|The words under the title are $($more.Length) characters; keep them to 300 or fewer. Say what changed for the player, not how it was fixed." }
        $sentences = @([regex]::Split($more, '(?<=[.!?])\s+(?=[A-Z"])') | Where-Object { $_.Trim() }).Count
        if ($sentences -gt 2) { $problems += "$($first.No)|The words under the title are $sentences sentences; keep them to one or two." }
        if ($test.Length -gt 250) { $problems += "$($first.No)|The Test: line is $($test.Length) characters; keep it to 250 or fewer, one or two steps." }

        $all = "$title $more $where $test"
        if ($all -match $codeWords) { $problems += "$($first.No)|""$($Matches[0])"" looks like a code, file, setting or pull request name; say it in plain words." }
        if (($all -replace '(?i)\s*The bots now live in the Hellhound app\.', '') -match $privateTopics) {
            $problems += "$($first.No)|""$($Matches[0])"" is a private topic that never goes in the patch notes."
        }
    }

    if ($blocks.Count -eq 0) { $problems += '1|The note file is empty.' }
    return $problems
}

if ($Check) {
    $toCheck = @($Files | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    if (-not $toCheck) {
        if (-not $From) { throw 'Give -From (and -To), or -Files, to say which notes to check.' }
        $toCheck = @(git diff --name-only --diff-filter=AM "$From...$To" -- 'docs/release-notes' |
            Where-Object { $_.EndsWith('.md') -and $_ -notmatch 'README\.md$' })
    }

    $bad = 0
    foreach ($file in $toCheck) {
        $problems = @(Test-NoteFile (Get-Content -Raw -Encoding utf8 $file))
        foreach ($p in $problems) {
            $no, $words = $p -split '\|', 2
            if ($env:GITHUB_ACTIONS) { Write-Host "::error file=$file,line=$no::$words" }
            else { Write-Host "${file}:${no}: $words" }
        }
        $bad += $problems.Count
    }

    if ($bad -gt 0) {
        Write-Host "$bad problem(s) in the patch notes. See docs/release-notes/README.md for how a note reads."
        exit 1
    }
    Write-Host "$($toCheck.Count) note file(s) checked, all fine."
    exit 0
}

if (-not $From) { throw 'Give -From: the version, tag or commit the notes start after.' }

# Which changes on the main line added note files, and which files.
$added = @{}
$current = $null
foreach ($line in @(git log --first-parent --diff-merges=first-parent --diff-filter=A --name-only --pretty=format:'@%H' "$From..$To" -- $notesFolders)) {
    if ($line.StartsWith('@')) { $current = $line.Substring(1); continue }
    if ($line -and $current -and $line -notmatch 'README\.md$' -and $line.EndsWith('.md')) {
        if (-not $added.ContainsKey($current)) { $added[$current] = @() }
        $added[$current] += $line
    }
}

# Pull requests left out of every patch note, on the owner's word (tools/release-notes-skip.txt: one number per line).
$skip = @{}
$skipFile = Join-Path $PSScriptRoot 'release-notes-skip.txt'
if (Test-Path $skipFile) {
    foreach ($line in Get-Content -Encoding utf8 $skipFile) {
        if ($line -match '^\s*#?(\d+)\s*$') { $skip[$Matches[1]] = $true }
    }
}

$result = @()
$log = (@(git log --first-parent --reverse --pretty=format:'%H%x1f%s%x1f%b%x1e' "$From..$To") -join "`n")
foreach ($record in ($log -split [char]0x1e)) {
    $fields = $record.Trim("`n") -split [char]0x1f
    if ($fields.Count -lt 2 -or -not $fields[0]) { continue }
    $hash = $fields[0].Trim(); $subject = $fields[1].Trim(); $body = if ($fields.Count -gt 2) { $fields[2] } else { '' }
    if ($subject -match '\(#(\d+)\)\s*$' -and $skip.ContainsKey($Matches[1])) { continue }
    if ($subject -match '^Merge pull request #(\d+)' -and $skip.ContainsKey($Matches[1])) { continue }

    # Bot changes go in the bot update's notes, everything else in the app's. Which code a change touched: note files, tools
    # and the generated message list do not count.
    $files = @(git diff-tree --no-commit-id --name-only -r -m --first-parent $hash | Where-Object { $_ })
    $code = @($files | Where-Object {
        -not $_.StartsWith('docs/release-notes/') -and -not $_.StartsWith('bots/bot-notes/') -and -not $_.StartsWith('tools/') -and
        -not $_.EndsWith('ServerMessageCatalog.Generated.cs') })
    $botFiles = @($code | Where-Object { $_.StartsWith('bots/') })
    $botNotesOnly = $code.Count -eq 0 -and @($files | Where-Object { $_.StartsWith('bots/bot-notes/') }).Count -gt 0
    $botOnly = ($code.Count -gt 0 -and $botFiles.Count -eq $code.Count) -or $botNotesOnly
    if ($Bots -and $botFiles.Count -eq 0 -and -not $botNotesOnly) { continue }
    if (-not $Bots -and $botOnly) { continue }

    # Kept out of the app's notes: Hellhound, the bots' own app (src/Hellhound, with the build files that only build it),
    # and any change whose message has a "No app notes" line.
    $notApp = @($code | Where-Object { -not $_.StartsWith('src/Hellhound/') -and $_ -notmatch '^src/Imlight\.Setup/(ManagerWindow\.)?Hellhound' -and -not $_.StartsWith('bots/') -and
        $_ -ne 'src/Imlight.sln' -and -not $_.StartsWith('.github/') })
    $hellhound = @($code | Where-Object { $_.StartsWith('src/Hellhound/') -or $_ -match '^src/Imlight\.Setup/(ManagerWindow\.)?Hellhound' }).Count -gt 0
    if (-not $Bots -and $hellhound -and $notApp.Count -eq 0) { continue }
    # And out of the bot updates' public notes too (2026-11-22: bots-v165's notes named the bots' app): Hellhound and
    # anything marked "No app notes" stay out of every changelog.
    if ($body -match '(?im)^\s*No app notes\s*$') { continue }
    if ($Bots -and $hellhound) { continue }

    if ($added.ContainsKey($hash)) {
        foreach ($file in $added[$hash]) {
            # The note as it reads now when the file is still there, so a note rewritten later reads that way for its
            # own version too (the app's What's New lists every version); else as it was added.
            $text = if (Test-Path $file) { Get-Content -Raw -Encoding utf8 $file } else { (@(git show "${hash}:$file") -join "`n") }
            $result += Read-NoteFile $text
        }
        continue
    }

    if ($subject -match '^Merge pull request') {
        $title = @($body -split "`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ }) | Select-Object -First 1
    }
    elseif ($subject -match '^Merge ') { continue }
    else { $title = $subject }

    if ($title) { $result += ($title.Trim() -replace '\s*\(#\d+\)\s*$', '') }
}

# One approved sentence may name Hellhound: the bot removal note says where the bots went.
$lines = @($result | Where-Object { ($_ -replace '(?i)\s*The bots now live in the Hellhound app\.', '') -notmatch $privateTopics })

if ($Format -eq 'Lines') { return $lines }

# One line back into its parts, as Ahziael reads it (src/Imlight.Setup/ManagerWindow.PatchNotes.cs).
function Split-Line([string]$line) {
    $parts = $line -split ' \| '
    $main = $parts[0].Trim()
    $kind = $null
    if ($main -match '^\**\s*(New|Fixed|Fix|Changed|Change)\s*:\s*\**\s*') {
        $word = $Matches[1].ToLowerInvariant()
        $kind = if ($word.StartsWith('fix')) { 'Fixed' } elseif ($word.StartsWith('change')) { 'Changed' } else { 'New' }
        $main = $main.Substring($Matches[0].Length).Trim()
    }
    if (-not $kind) {
        $kind = if ($main -match "(?i)\b(fix|fixes|fixed|repair|repaired|no longer|stuck|broken|crash|crashed|wrong|missing|instead of|glitch|bug|freeze|froze|frozen|did nothing|didn't|doesn't|not working|lost|hang|hung)\b") { 'Fixed' }
                elseif ($main -match '(?i)^(add|adds|added|new|make|makes|let|lets|show|shows|give|gives|allow|allows|build|builds|bring|brings)\b') { 'New' }
                else { 'Changed' }
    }
    $title = $main; $detail = ''
    $stop = $main.IndexOf('. ')
    if ($stop -gt 0 -and $stop -lt $main.Length - 2) { $title = $main.Substring(0, $stop); $detail = $main.Substring($stop + 2).Trim() }
    $note = [pscustomobject]@{ Kind = $kind; Title = $title.TrimEnd('.'); Detail = $detail; Where = ''; Test = ''; Area = 'Other'; Highlight = $false; Line = $line }
    foreach ($part in ($parts | Select-Object -Skip 1 | ForEach-Object { $_.Trim() })) {
        if ($part -match '^Where:\s*(.*)$') { $note.Where = $Matches[1] }
        elseif ($part -match '^(How to test|Test):\s*(.*)$') { $note.Test = $Matches[2] }
        elseif ($part -match '^Area:\s*(.*)$') { if ($areas -contains $Matches[1].Trim()) { $note.Area = $Matches[1].Trim() } }
        elseif ($part -eq 'Highlight') { $note.Highlight = $true }
        else { $note.Detail = (($note.Detail, $part) | Where-Object { $_ }) -join ' ' }
    }
    return $note
}

$notes = @($lines | ForEach-Object { Split-Line $_ })
if ($Format -eq 'Short') { return @($notes | ForEach-Object { "$($_.Kind): $($_.Title)" }) }

# The release page. Biggest first: the highlights, then New, Changed and Fixed, each in groups by area.
$byOrder = { param($list) @($list | Sort-Object { [array]::IndexOf($kindOrder, $_.Kind) }, { [array]::IndexOf($areas, $_.Area) } -Stable) }
$highlights = @(& $byOrder @($notes | Where-Object Highlight) | Select-Object -First $maxHighlights)
if ($highlights.Count -eq 0) {
    # Nothing marked: the first few new things stand in, so the top of the page still says what matters.
    $highlights = @(& $byOrder @($notes | Where-Object Kind -eq 'New') | Select-Object -First 3)
}
$rest = @(& $byOrder @($notes | Where-Object { $highlights -notcontains $_ }))

$count = @()
foreach ($k in $kindOrder) {
    $n = @($notes | Where-Object Kind -eq $k).Count
    if ($n -eq 0) { continue }
    $count += switch ($k) {
        'New' { "$n new thing$(if ($n -ne 1) { 's' })" }
        'Changed' { "$n change$(if ($n -ne 1) { 's' })" }
        'Fixed' { "$n fix$(if ($n -ne 1) { 'es' })" }
    }
}
$countWords = if ($count.Count -gt 1) { ($count[0..($count.Count - 2)] -join ', ') + ' and ' + $count[-1] } else { $count -join '' }

$out = [System.Collections.Generic.List[string]]::new()
$out.Add("## What's new")
if ($notes.Count -eq 0) {
    $out.Add('- Small fixes and improvements.')
    return $out
}

$out.Add("This update has $countWords.")
if ($highlights.Count -gt 0) {
    $out.Add(''); $out.Add('**Highlights**'); $out.Add('')
    foreach ($n in $highlights) { $out.Add("- $($n.Title)") }
}

foreach ($k in $kindOrder) {
    $group = @($rest | Where-Object Kind -eq $k)
    if ($group.Count -eq 0) { continue }
    $out.Add(''); $out.Add("### $k")
    $named = @($group | Where-Object Area -ne 'Other').Count -gt 0
    foreach ($area in $areas) {
        $inArea = @($group | Where-Object Area -eq $area)
        if ($inArea.Count -eq 0) { continue }
        if ($named) { $out.Add(''); $out.Add("**$(if ($area -eq 'Other') { 'Everything else' } else { $area })**"); $out.Add('') }
        foreach ($n in $inArea) { $out.Add("- $($n.Title)") }
    }
}

$explained = @(@($highlights) + @($rest) | Where-Object { $_.Detail -or $_.Where -or $_.Test })
if ($explained.Count -gt 0) {
    $out.Add(''); $out.Add('<details>'); $out.Add('<summary>More about each change: what it does, where to find it and how to test it</summary>'); $out.Add('')
    foreach ($n in $explained) {
        $out.Add("- **$($n.Title)**$(if ($n.Detail) { ": $($n.Detail)" })")
        if ($n.Where) { $out.Add("  - Where: $($n.Where)") }
        if ($n.Test) { $out.Add("  - How to test: $($n.Test)") }
    }
    $out.Add(''); $out.Add('</details>')
}

# Every change's whole line, hidden on the page, for Ahziael's What's New (its Show me and How to test buttons).
$hidden = @('', '<!-- ahziael-notes') + @(@(@($highlights) + @($rest)) | ForEach-Object { $_.Line -replace '-->', '->' }) + @('-->')

# GitHub keeps a release's words up to 125,000 characters. A very big update drops the folded detail first: the app's
# hidden block still has every word, and the page still lists every change.
$length = (($out + $hidden) | Measure-Object -Property Length -Sum).Sum + $out.Count + $hidden.Count
if ($length -gt 110000) {
    $start = $out.IndexOf('<details>')
    if ($start -gt 0) {
        $out.RemoveRange($start, $out.Count - $start)
        $out.Add("More about each change, where to find it and how to test it is on Ahziael's What's New page.")
    }
}

# Still too long (many versions at once): the hidden lines keep only their title, detail, area and highlight, and
# then only their kind, title, area and highlight.
if ((($out + $hidden) | Measure-Object -Property Length -Sum).Sum -gt 120000) {
    $hidden = @($hidden | ForEach-Object { $_ -replace ' \| (Where|Test): [^|]*(?= \||$)', '' })
}
if ((($out + $hidden) | Measure-Object -Property Length -Sum).Sum -gt 120000) {
    $hidden = @('', '<!-- ahziael-notes') + @(@(@($highlights) + @($rest)) | ForEach-Object {
        "$($_.Kind): $($_.Title)$(if ($_.Area -ne 'Other') { " | Area: $($_.Area)" })$(if ($_.Highlight) { ' | Highlight' })" -replace '-->', '->' }) + @('-->')
}

foreach ($line in $hidden) { $out.Add($line) }
return $out
