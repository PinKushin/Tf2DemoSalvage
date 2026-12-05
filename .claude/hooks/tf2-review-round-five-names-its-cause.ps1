# Reminds the lead, when a fifth-or-later review brief is written, that the round count is itself a symptom (D269).
# A reminder only: never asks, never denies.
#
# WHY. B876 reached review round 7 (2026-11-30), and the owner had seen the same on other bugs: "if we are hitting more
# than 3-4 review rounds before the reviews start coming back clean, theres something going wrong", and "some things
# obviously could take longer, but it shouldnt be happening every time". On B876 the cause was a METHOD fault (a timeline
# rule tested only on the path a finding named; code removed with no test that could reach its case), which another round
# of fixes does not change. The owner chose the form: "hook should remind, not ask, not deny, just act as a memory which
# pops up when reviews go crazy" - a memory line is read too early or not at all, so this surfaces at the moment it applies.
#
# HOW. PostToolUse on Write. A file named `<bug>-review-<N>.md` (the credits-queue convention, e.g.
# F:\credits-queue\prompts\b876-review-7.md) with N >= 5 adds context naming D269; anything else is silent.
#
# Fails open (exit 0) on unreadable input. Tests: tf2-review-round-five-names-its-cause.tests.json.

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

try {
    $raw = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($raw)) { exit 0 }

    $call = $raw | ConvertFrom-Json
    if ([string]$call.tool_name -ne 'Write') { exit 0 }

    $path = [string]$call.tool_input.file_path
    if ($path -notmatch '-review-(\d+)\.md$') { exit 0 }
    $round = [int]$Matches[1]
    if ($round -lt 5) { exit 0 }

    $note = "Review round ${round}: more than 3-4 rounds before clean usually means the work reaching review is wrong " +
        '(D269, docs/memory/a-fifth-review-round-is-a-symptom.md). Name why the earlier rounds kept finding defects and ' +
        'change the method, not only the fixes: test a re-expressed engine rule on every path and seek clock at once; ' +
        'no removal without a test that reaches its case. Some bugs take longer; it should not be every time.'
    @{ hookSpecificOutput = @{ hookEventName = 'PostToolUse'; additionalContext = $note } } | ConvertTo-Json -Compress
    exit 0
}
catch {
    [Console]::Error.WriteLine("tf2-review-round-five-names-its-cause: $($_.Exception.Message)")
    exit 0
}
