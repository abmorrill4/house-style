```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Write safety signal words in capitals. | Error |  | Warning: Keep hands clear. | WARNING: Keep hands clear. | Safety signal words are written in capitals: DANGER, WARNING, CAUTION, NOTICE. |
| Term | Danger | DANGER |  | Error |  | Danger: Keep hands clear. | DANGER: Keep hands clear. | Do not write them as "Danger" or "Warning" at the start of a safety statement. |
| Term | Warning | WARNING |  | Error |  | Warning: Keep hands clear. | WARNING: Keep hands clear. | Do not write them as "Danger" or "Warning" at the start of a safety statement. |
| Guideline |  |  | State the hazard, consequence, and action to avoid it, in that order. | Warning |  | Keep hands clear to avoid injury from the rotating blade. | Rotating blade can cut hands. Keep hands clear. | State the hazard, the consequence and the action to avoid it, in that order. |
| Guideline |  |  | Put each safety statement before the step it applies to. | Error |  | 1. Remove the guard. WARNING: Moving parts can injure you. | WARNING: Moving parts can injure you. 1. Remove the guard. | Put a safety statement before the step it applies to, never after. |
| Word | should | must |  | Error |  | You should wear safety glasses. | You must wear safety glasses. | Use "must" for mandatory actions. |
| Guideline |  |  | Use must for mandatory actions. | Error |  | Wear safety glasses. | You must wear safety glasses. | Use "must" for mandatory actions. |
| Guideline |  |  | Do not use should in a safety statement. | Error |  | You should wear safety glasses. | You must wear safety glasses. | Do not use "should" in a safety statement. |
| Guideline |  |  | Reserve may for permission, not ability. | Error | May means can only when expressing permission. | The tool may cut steel. | The tool can cut steel. | Do not use "may" to mean "can". |
| Word | may | can |  | Error | May means can only when expressing permission. | The tool may cut steel. | The tool can cut steel. | Do not use "may" to mean "can". |
| Guideline |  |  | Put SI units first and imperial units in parentheses. | Warning |  | The length is 1 in (25 mm). | The length is 25 mm (1 in). | SI units first, with imperial in parentheses: 25 mm (1 in). |
| Pattern | \b\d+(?:\.\d+)?(?:mm|kg|Nm|Ah|V)\b |  |  | Error |  | Apply 18V to the input. | Apply 18 V to the input. | Leave a space between a value and its unit: 18 V, not 18V. |
| Pattern | \b\d+(?:\.\d+)?(?:mm|kg|Nm|Ah)\b |  |  | Error |  | The mass is 5kg. | The mass is 5 kg. | The same applies to mm, kg, Nm and Ah. |
| Term | N-m, N·m | Nm |  | Error |  | Set the torque to 8 N-m. | Set the torque to 8 Nm. | Do not use "N-m" or "N·m". |
| Term | RPM | rpm |  | Error |  | Set the speed to 800 RPM. | Set the speed to 800 rpm. | Write "rpm" in lowercase. |
| Guideline |  |  | Write numeric ranges with to between the numbers. | Error |  | Set the range to 5-10 mm. | Set the range to 5 to 10 mm. | Write ranges with "to" (5 to 10 mm), never with a hyphen or dash between the numbers. |
| Pattern | \b\d+(?:\.\d+)?[-–—]\d+(?:\.\d+)?\smm\b |  |  | Error |  | Set the range to 5-10 mm. | Set the range to 5 to 10 mm. | Write ranges with "to" (5 to 10 mm), never with a hyphen or dash between the numbers. |
| Guideline |  |  | Use a decimal point, not a decimal comma. | Error |  | The length is 2,5 mm. | The length is 2.5 mm. | Use a decimal point, not a decimal comma. |
| Pattern | \b\d+,\d+\b |  |  | Error |  | The length is 2,5 mm. | The length is 2.5 mm. | Use a decimal point, not a decimal comma. |
| Term | Bitlock | BitLock |  | Error |  | Install the Bitlock chuck system. | Install the BitLock chuck system. | BitLock (the chuck system) |
| Term | Torqsense | TorqSense |  | Error |  | The Torqsense clutch is electronic. | The TorqSense clutch is electronic. | TorqSense (the electronic clutch) |
| Term | Powercell | PowerCell |  | Error |  | Replace the Powercell battery pack. | Replace the PowerCell battery pack. | PowerCell (battery packs) |
| Term | Quick Release, Quickrelease | QuickRelease |  | Error |  | Use the Quick Release system. | Use the QuickRelease system. | QuickRelease, one word |
| Pattern | \bKT\d{5}\b | KT- followed by five digits |  | Error |  | Order part KT04821. | Order part KT-04821. | Never "KT04821" or "KT 04821". |
| Pattern | \bKT\s\d{5}\b | KT- followed by five digits |  | Error |  | Order part KT 04821. | Order part KT-04821. | Never "KT04821" or "KT 04821". |
| Term | Accumulator | battery pack |  | Error |  | Replace the accumulator. | Replace the battery pack. |  |
| Term | Charging unit | charger |  | Error |  | Connect the charging unit. | Connect the charger. |  |
| Term | On/off button | power switch |  | Error |  | Press the on/off button. | Press the power switch. |  |
| Word | unplug from the tool | disconnect |  | Error |  | Unplug the cable from the tool. | Disconnect the cable. |  |
| Term | Screw down | tighten |  | Error |  | Screw down the fastener. | Tighten the fastener. |  |
| Guideline |  |  | Use loosen instead of unscrew when the fastener stays in place. | Warning |  | Unscrew the fastener without removing it. | Loosen the fastener without removing it. |  |
| Term | Unscrew | loosen |  | Warning | When the fastener stays in place. | Unscrew the fastener without removing it. | Loosen the fastener without removing it. | loosen \| unscrew (when the fastener stays in place) |
| Term | Grease gun product | lubricant |  | Error |  | Apply grease gun product to the gears. | Apply lubricant to the gears. |  |
| Word | ensure, insure | make sure |  | Error |  | Ensure the guard is secure. | Make sure the guard is secure. | Write "make sure" instead of "ensure" or "insure" in procedures. |
| Guideline |  |  | Use make sure instead of ensure or insure in procedures. | Error |  | Ensure the guard is secure. | Make sure the guard is secure. | Write "make sure" instead of "ensure" or "insure" in procedures. |
| Guideline |  |  | Limit each step to one action. | Warning |  | 1. Remove the battery and clean the contacts. | 1. Remove the battery. 2. Clean the contacts. | One action per step. |
| Guideline |  |  | Begin each step with a verb. | Warning |  | 1. The battery must be removed. | 1. Remove the battery. | Begin each step with a verb. |
| Guideline |  |  | State the tool and its size before the action when one is needed. | Warning |  | Tighten the screw using a 4 mm hex key. | Use a 4 mm hex key to tighten the screw. | State the tool and its size before the action where one is needed. |
| Term | fig. | Figure |  | Error |  | See fig. 3 for the location. | See Figure 3 for the location. | Refer to figures as "Figure 3", not "fig. 3" or "Fig 3". |
| Term | Fig | Figure |  | Error |  | See Fig 3 for the location. | See Figure 3 for the location. | Refer to figures as "Figure 3", not "fig. 3" or "Fig 3". |
| Guideline |  |  | Refer to numbered sections or figures instead of text as above or below. | Error |  | See the steps above for removal instructions. | See Section 6 for removal instructions. | Do not refer to text as "above" or "below". |
| Word | above, below |  |  | Error |  | See the steps above for removal instructions. | See Section 6 for removal instructions. | Do not refer to text as "above" or "below". |
| Guideline |  |  | Send every manual to the test lab for a walk-through before release. | Warning |  | Release the manual without a test lab walk-through. | Send the manual to the test lab for a walk-through before release. | Every manual goes to the test lab for a walk-through before release. |
| Guideline |  |  | Allow ten working days for the test lab walk-through. | Warning |  | Schedule the walk-through five working days before release. | Schedule the walk-through ten working days before release. | Allow ten working days. |
```