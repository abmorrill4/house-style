```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Write safety signal words in capitals. | Warning |  | Danger: The blade can cause injury. | DANGER: The blade can cause injury. | Safety signal words are written in capitals: DANGER, WARNING, CAUTION, NOTICE. Do not write them as "Danger" or "Warning" at the start of a safety statement. |
| Guideline |  |  | Write safety signal words in capitals at the start of a safety statement. | Error |  | Warning: The blade can cause injury. | WARNING: The blade can cause injury. | Safety signal words are written in capitals: DANGER, WARNING, CAUTION, NOTICE. Do not write them as "Danger" or "Warning" at the start of a safety statement. |
| Guideline |  |  | State the hazard, consequence, and action to avoid it in that order. | Warning |  | To avoid injury, keep hands clear because the blade can cut you. | The blade can cut you, causing injury; keep hands clear. | State the hazard, the consequence and the action to avoid it, in that order. |
| Guideline |  |  | Put each safety statement before the step it applies to. | Error |  | Step 1: Start the tool. WARNING: Keep hands clear of the blade. | WARNING: Keep hands clear of the blade. Step 1: Start the tool. | Put a safety statement before the step it applies to, never after. |
| Guideline |  |  | Use must for mandatory actions. | Warning |  | You should wear safety glasses. | You must wear safety glasses. | Use "must" for mandatory actions. |
| Guideline |  |  | Do not use should in a safety statement. | Error |  | WARNING: You should wear safety glasses. | WARNING: You must wear safety glasses. | Do not use "should" in a safety statement. |
| Guideline |  |  | Reserve may for permission, not ability. | Error |  | You may use the tool to remove the screw. | You can use the tool to remove the screw. | Do not use "may" to mean "can". Reserve "may" for permission. |
| Guideline |  |  | Put SI units first and imperial units in parentheses. | Warning |  | Set the clearance to 1 in (25 mm). | Set the clearance to 25 mm (1 in). | SI units first, with imperial in parentheses: 25 mm (1 in). |
| Pattern | `\d+(?:\.\d+)?(?:V|mm|kg|Nm|Ah)` |  |  | Warning |  | The battery voltage is 18V. | The battery voltage is 18 V. | Leave a space between a value and its unit: 18 V, not 18V. The same applies to mm, kg, Nm and Ah. |
| Pattern | `N-m` | Nm |  | Error |  | Tighten the fastener to 4 N-m. | Tighten the fastener to 4 Nm. | Write torque in Nm. Do not use "N-m" or "N·m". |
| Pattern | `N·m` | Nm |  | Error |  | Tighten the fastener to 4 N·m. | Tighten the fastener to 4 Nm. | Write torque in Nm. Do not use "N-m" or "N·m". |
| Word | RPM | rpm |  | Warning |  | The spindle speed is 500 RPM. | The spindle speed is 500 rpm. | Write "rpm" in lowercase. Not "RPM". |
| Pattern | `\d+[-–—]\d+` | to |  | Error |  | Set the clearance to 5-10 mm. | Set the clearance to 5 to 10 mm. | Write ranges with "to" (5 to 10 mm), never with a hyphen or dash between the numbers. |
| Pattern | `\d+,\d+` | . |  | Warning |  | Set the clearance to 2,5 mm. | Set the clearance to 2.5 mm. | Use a decimal point, not a decimal comma. |
| Term | Bitlock | BitLock |  | Error |  | Install the Bitlock chuck system. | Install the BitLock chuck system. | BitLock (the chuck system) |
| Term | Torqsense | TorqSense |  | Error |  | The Torqsense electronic clutch is engaged. | The TorqSense electronic clutch is engaged. | TorqSense (the electronic clutch) |
| Term | Powercell | PowerCell |  | Error |  | Remove the Powercell battery pack. | Remove the PowerCell battery pack. | PowerCell (battery packs) |
| Pattern | `Quick\sRelease` | QuickRelease |  | Warning |  | Press the Quick Release button. | Press the QuickRelease button. | QuickRelease, one word |
| Pattern | `KT\d{5}` | KT- followed by five digits |  | Error |  | Install part KT04821. | Install part KT-04821. | Write part numbers as KT- followed by five digits, for example KT-04821. Never "KT04821" or "KT 04821". |
| Pattern | `KT\s\d{5}` | KT- followed by five digits |  | Error |  | Install part KT 04821. | Install part KT-04821. | Write part numbers as KT- followed by five digits, for example KT-04821. Never "KT04821" or "KT 04821". |
| Guideline |  |  | Write common part names in lowercase. | Warning |  | Attach the Side Handle to the tool. | Attach the side handle to the tool. | Common part names are lowercase: trigger, side handle, belt clip. |
| Word | accumulator | battery pack |  | Error |  | Replace the accumulator. | Replace the battery pack. | \| battery pack \| accumulator \| |
| Word | charging unit | charger |  | Error |  | Connect the charging unit. | Connect the charger. | \| charger \| charging unit \| |
| Word | on/off button | power switch |  | Error |  | Press the on/off button. | Press the power switch. | \| power switch \| on/off button \| |
| Word | unplug from the tool | disconnect |  | Error |  | Unplug the battery pack from the tool. | Disconnect the battery pack. | \| disconnect \| unplug from the tool \| |
| Word | screw down | tighten |  | Error |  | Screw down the fastener. | Tighten the fastener. | \| tighten \| screw down \| |
| Guideline |  |  | Use loosen instead of unscrew when the fastener stays in place. | Warning |  | Unscrew the fastener without removing it. | Loosen the fastener without removing it. | \| loosen \| unscrew (when the fastener stays in place) \| |
| Word | grease gun product | lubricant |  | Error |  | Apply grease gun product to the gears. | Apply lubricant to the gears. | \| lubricant \| grease gun product \| |
| Guideline |  |  | Write make sure instead of ensure or insure in procedures. | Warning |  | Ensure the guard is attached before starting. | Make sure the guard is attached before starting. | "Insure" means to provide insurance. Write "make sure" instead of "ensure" or "insure" in procedures. |
| Guideline |  |  | Include one action in each step. | Warning |  | Remove the battery pack and clean the contacts. | Remove the battery pack. | One action per step. |
| Guideline |  |  | Begin each step with a verb. | Warning |  | The battery pack must be removed. | Remove the battery pack. | Begin each step with a verb. |
| Guideline |  |  | State the tool and its size before the action when one is needed. | Warning |  | Tighten the fastener with a 10 mm wrench. | Use a 10 mm wrench to tighten the fastener. | State the tool and its size before the action where one is needed. |
| Pattern | `fig\.\s\d+` | Figure |  | Warning |  | See fig. 3 for the part location. | See Figure 3 for the part location. | Refer to figures as "Figure 3", not "fig. 3" or "Fig 3". |
| Pattern | `Fig\s\d+` | Figure |  | Warning |  | See Fig 3 for the part location. | See Figure 3 for the part location. | Refer to figures as "Figure 3", not "fig. 3" or "Fig 3". |
| Guideline |  |  | Refer to a figure using the word Figure followed by its number. | Warning |  | See Figure 3 for the part location. | See Figure 3 for the part location. | Refer to figures as "Figure 3", not "fig. 3" or "Fig 3". |
| Guideline |  |  | Refer to the numbered section or figure instead of referring to text as above or below. | Error |  | See the procedure above. | See Section 6. | Do not refer to text as "above" or "below". Refer to the numbered section or figure. |
```