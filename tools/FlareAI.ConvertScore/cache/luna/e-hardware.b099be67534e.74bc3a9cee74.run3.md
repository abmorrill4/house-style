```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Write safety signal words in capitals. | Warning |  | Danger: rotating parts can cause injury. | DANGER: rotating parts can cause injury. | Safety signal words are written in capitals: DANGER, WARNING, CAUTION, NOTICE. |
| Guideline |  |  | Write DANGER and WARNING in capitals at the start of a safety statement. | Warning |  | Warning: rotating parts can cause injury. | WARNING: rotating parts can cause injury. | Do not write them as "Danger" or "Warning" at the start of a safety statement. |
| Guideline |  |  | State the hazard, consequence, and action to avoid it in that order. | Warning |  | Wear gloves to avoid injury from sharp edges. | Sharp edges can cut your hands; wear gloves to avoid injury. | State the hazard, the consequence and the action to avoid it, in that order. |
| Guideline |  |  | Put each safety statement before the step it applies to. | Error |  | Step 1: Remove the guard. WARNING: The blade can cut your hand. | WARNING: The blade can cut your hand. Step 1: Remove the guard. | Put a safety statement before the step it applies to, never after. |
| Guideline |  |  | Use must to state mandatory actions. | Warning |  | You should disconnect the tool before service. | You must disconnect the tool before service. | Use "must" for mandatory actions. |
| Guideline |  |  | Do not use should in a safety statement. | Warning |  | You should wear eye protection. | You must wear eye protection. | Do not use "should" in a safety statement. |
| Guideline |  |  | Use may only to express permission, not ability. | Warning |  | The tool may operate at 18 V. | The tool can operate at 18 V. | Do not use "may" to mean "can". |
| Guideline |  |  | Put SI units before imperial units and put imperial units in parentheses. | Warning |  | The shaft is 1 in (25 mm) long. | The shaft is 25 mm (1 in) long. | SI units first, with imperial in parentheses: 25 mm (1 in). |
| Pattern | `\d(?:\.\d+)?(?:V|mm|kg|Nm|Ah)\b` |  |  | Warning |  | The supply is 18V. | The supply is 18 V. | Leave a space between a value and its unit: 18 V, not 18V. |
| Pattern | `\d(?:\.\d+)?(?:V|mm|kg|Nm|Ah)\b` |  |  | Warning |  | The part weighs 2kg. | The part weighs 2 kg. | The same applies to mm, kg, Nm and Ah. |
| Pattern | `\bN-m\b` | Nm |  | Warning |  | Tighten the fastener to 12 N-m. | Tighten the fastener to 12 Nm. | Write torque in Nm. |
| Pattern | `\bN·m\b` | Nm |  | Warning |  | Tighten the fastener to 12 N·m. | Tighten the fastener to 12 Nm. | Do not use "N-m" or "N·m". |
| Term | RPM | rpm |  | Warning |  | Set the speed to 500 RPM. | Set the speed to 500 rpm. | Write "rpm" in lowercase. |
| Pattern | `\d+\s*[-–—]\s*\d+` | to |  | Error |  | Set the speed to 5-10 mm. | Set the speed to 5 to 10 mm. | Write ranges with "to" (5 to 10 mm), never with a hyphen or dash between the numbers. |
| Pattern | `\b\d+,\d+\b` | . |  | Warning |  | Set the gap to 1,5 mm. | Set the gap to 1.5 mm. | Use a decimal point, not a decimal comma. |
| Term | Bitlock | BitLock |  | Error |  | Bitlock is the chuck system. | BitLock is the chuck system. | BitLock (the chuck system) |
| Term | Torqsense | TorqSense |  | Error |  | Torqsense is the electronic clutch. | TorqSense is the electronic clutch. | TorqSense (the electronic clutch) |
| Term | Powercell | PowerCell |  | Error |  | Powercell is the battery pack. | PowerCell is the battery pack. | PowerCell (battery packs) |
| Term | Quick Release | QuickRelease |  | Error |  | Install the Quick Release accessory. | Install the QuickRelease accessory. | QuickRelease, one word |
| Pattern | `\bKT\d{5}\b` | KT- followed by five digits |  | Error |  | Order part KT04821. | Order part KT-04821. | Write part numbers as KT- followed by five digits, for example KT-04821. |
| Pattern | `\bKT\s\d{5}\b` | KT- followed by five digits |  | Error |  | Order part KT 04821. | Order part KT-04821. | Never "KT04821" or "KT 04821". |
| Guideline |  |  | Write common part names in lowercase. | Warning |  | Replace the Trigger. | Replace the trigger. | Common part names are lowercase: trigger, side handle, belt clip. |
| Word | accumulator | battery pack |  | Warning |  | Install the accumulator. | Install the battery pack. |  |
| Word | charging unit | charger |  | Warning |  | Connect the charging unit. | Connect the charger. |  |
| Word | on/off button | power switch |  | Warning |  | Press the on/off button. | Press the power switch. |  |
| Word | unplug from the tool | disconnect |  | Warning |  | Unplug from the tool before service. | Disconnect before service. |  |
| Word | screw down | tighten |  | Warning |  | Screw down the fastener. | Tighten the fastener. |  |
| Guideline |  |  | Use loosen instead of unscrew when the fastener stays in place. | Warning |  | Unscrew the fastener without removing it. | Loosen the fastener without removing it. | loosen \| unscrew (when the fastener stays in place) |
| Word | grease gun product | lubricant |  | Warning |  | Apply grease gun product to the gears. | Apply lubricant to the gears. |  |
| Guideline |  |  | Write make sure instead of ensure or insure in procedures. | Warning |  | Ensure the tool is disconnected before service. | Make sure the tool is disconnected before service. | "Insure" means to provide insurance. |
| Guideline |  |  | Include one action in each step. | Warning |  | Remove the battery and inspect the contacts. | Remove the battery. | One action per step. |
| Guideline |  |  | Begin each step with a verb. | Warning |  | The battery must be removed. | Remove the battery. | Begin each step with a verb. |
| Guideline |  |  | State the tool and its size before the action when one is needed. | Warning |  | Tighten the screw with a 5 mm hex key. | Use a 5 mm hex key to tighten the screw. | State the tool and its size before the action where one is needed. |
| Pattern | `\bfig\.\s\d+` | Figure |  | Warning |  | See fig. 3 for the assembly. | See Figure 3 for the assembly. | Refer to figures as "Figure 3", not "fig. 3" or "Fig 3". |
| Pattern | `\bFig\s\d+` | Figure |  | Warning |  | See Fig 3 for the assembly. | See Figure 3 for the assembly. | Refer to figures as "Figure 3", not "fig. 3" or "Fig 3". |
| Guideline |  |  | Refer to a numbered section or figure instead of referring to text as above or below. | Warning |  | See the instructions above. | See Section 3.2 for the instructions. | Do not refer to text as "above" or "below". |
| Guideline |  |  | Refer to the numbered section or figure instead of referring to text as above or below. | Warning |  | See the instructions below. | See Figure 3 for the instructions. | Refer to the numbered section or figure. |
```