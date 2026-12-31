# Lint Topic and Fix All leave code alone: a code snippet's code, a script in the body and an equation. The words around the
# code, and the code snippet's caption, are still linted and changed.
param($Fixture)
$run = Start-FlareE2E -Fixture $Fixture -Force
$topic = Join-Path $run.Project "Content\alerts\code-e2e.htm"
$xml = @'
<?xml version="1.0" encoding="utf-8"?>
<html xmlns:MadCap="http://www.madcapsoftware.com/Schemas/MadCap.xsd">
    <head>
        <title>Code</title>
    </head>
    <body>
        <h1>Code</h1>
        <p>First utilize the form.</p>
        <MadCap:codeSnippet>
            <MadCap:codeSnippetCopyButton />
            <MadCap:codeSnippetCaption>
                <p>Utilize the API</p>
            </MadCap:codeSnippetCaption>
            <MadCap:codeSnippetBody MadCap:useLineNumbers="False" MadCap:lineNumberStart="1" MadCap:continue="False" xml:space="preserve" style="mc-code-lang: JavaScript;">var x = please.utilize(); print('please utilize');</MadCap:codeSnippetBody>
        </MadCap:codeSnippet>
        <p>Work out <MadCap:equation>utilize + 1</MadCap:equation> first.</p>
        <script type="text/javascript">var message = 'please utilize';</script>
        <p>Then utilize the form.</p>
    </body>
</html>
'@
[IO.File]::WriteAllText($topic, $xml, (New-Object Text.UTF8Encoding($false)))
function Body { (Send-E2E bodyXml).value.xml }
function Code([string]$Name, [string]$From) { [regex]::Match($From, "(?s)<$Name[ >].*?</$Name>").Value }

Send-E2E open $topic | Out-Null
Invoke-RibbonMenu -Button "Lint Topic" -Item "Rules Only"
$rows = @((Wait-PaneDone 300).pane.panel.rows | Where-Object { $_.excerpt -match "utilize|please" })
Save-E2EScreenshot "code-not-changed-linted"
Assert-E2E ($rows.Count -eq 3) "the two paragraphs and the caption have an issue, and the code has none (rows: $(($rows.text) -join ' | '))"
$before = Body
Send-E2E click "Fix All" | Out-Null
Wait-Until { (Body) -ne $before } 30 "the words around the code to change" | Out-Null
$after = Body
Save-E2EScreenshot "code-not-changed-fixed"
foreach ($name in "MadCap:codeSnippetBody", "MadCap:equation", "script") {
    $was = Code $name $before
    Assert-E2E ($was -match "utilize") "$name is in the topic: $before"
    Assert-E2E ((Code $name $after) -ceq $was) "$name is as it was: $after"
}
Assert-E2E ([regex]::Matches($after, "MadCap:change ").Count -ge 6) "the three issues were changed as tracked changes: $after"
[System.Windows.Forms.SendKeys]::SendWait("^z")
Wait-Until { (Body) -eq $before } 15 "one Ctrl+Z to restore the topic" | Out-Null
