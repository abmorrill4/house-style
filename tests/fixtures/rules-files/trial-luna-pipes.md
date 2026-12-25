```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Pattern | \b(?:IOS|Ios)\b |  |  | Warning |  | Install IOS on the device. | Install iOS on the device. | iOS, not IOS or Ios. |
| Pattern | \b\d+(?:GB|MB)\b |  |  | Warning |  | The file is 5GB. | The file is 5 GB. | - put a space between number and unit, 5 GB not 5GB |
| Pattern | ^(?:There is|There are)\b |  |  | Warning |  | There is a new report. | A new report is available. | - Dont start a sentence with "There is" or "There are" |
```
