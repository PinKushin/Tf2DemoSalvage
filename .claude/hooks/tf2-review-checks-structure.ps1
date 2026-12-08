# Refuses a review brief that does not ask for the structure check (D283). Reminds the lead's own /code-review.
#
# WHY. The playback core was built as a whole-demo function of the tick; TF2 reads the demo from the front and steps
# small state once a frame. Months of reviews read the rules inside that shape and none asked about the shape. Then a
# structure audit claimed "every consumer reads through IMomentSource" from a header, and only a count showed 13 files
# using it against 83 naming DemoTimeline. Owner, 2026-12-08: "Make sure reviews check this sort of thing from here on
# too please. Maybe make a tool or something". A memory line is read at session start and forgotten by the brief; the
# check has to be IN the brief each reviewer receives, which is where this hook looks (same reason as
# require-subagent-terse-mode.ps1).
#
# HOW. PreToolUse on Agent (prompt) and *delegate_task (task): a brief whose first 800 characters say "review" must
# contain the marker "STRUCTURE CHECK". Deny names the paragraph to paste. On Skill code-review: additional context,
# no deny (the lead's own pass has no brief to edit).
#
# Fails open (exit 0) on unreadable input. Tests: tf2-review-checks-structure.tests.json.

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

$Marker = 'STRUCTURE CHECK'
$Paragraph = 'STRUCTURE CHECK (D283): run `pwsh build/structure-check.ps1 -Base <base>` in the worktree and judge every ' +
    'hit. For each state the change adds or alters, name the engine function it mirrors (file:line) and say whether ' +
    'the engine holds it per frame or we derive it from a tick or the whole demo. Check every "all/every/only X goes ' +
    'through Y" claim by counting references (agent-lsp find_references, or the script''s -Census), never from a header.'

try {
    $raw = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($raw)) { exit 0 }
    $call = $raw | ConvertFrom-Json
    $tool = [string]$call.tool_name

    if ($tool -eq 'Skill') {
        if ([string]$call.tool_input.skill -notmatch 'code-review') { exit 0 }
        $note = "Run the structure check in this review too: $Paragraph"
        @{ hookSpecificOutput = @{ hookEventName = 'PreToolUse'; additionalContext = $note } } | ConvertTo-Json -Compress
        exit 0
    }

    $text = if ($tool -eq 'Agent') { [string]$call.tool_input.prompt }
        elseif ($tool -like '*delegate_task') { [string]$call.tool_input.task }
        else { exit 0 }
    $head = $text.Substring(0, [Math]::Min(800, $text.Length))
    if ($head -notmatch '(?i)\breview') { exit 0 }
    if ($text.Contains($Marker)) { exit 0 }

    $reason = 'Blocked: a review brief must ask for the structure check (owner, 2026-12-08; D283). Paste this into ' +
        "the brief: $Paragraph"
    @{ hookSpecificOutput = @{
          hookEventName = 'PreToolUse'
          permissionDecision = 'deny'
          permissionDecisionReason = $reason } } | ConvertTo-Json -Compress
    exit 0
}
catch {
    [Console]::Error.WriteLine("tf2-review-checks-structure: $($_.Exception.Message)")
    exit 0
}
