```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Write safety signal words in capitals. | Error |  | Danger: The blade can cut your hand. | DANGER: The blade can cut your hand. | Safety signal words are written in capitals: DANGER, WARNING, CAUTION, NOTICE. Do not write them as "Danger" or "Warning" at the start of a safety statement. |
| Guideline |  |  | State the hazard, consequence and action in that order. | Warning |  | WARNING: Stop the tool to avoid injury from the moving blade. | WARNING: The moving blade can cause injury. Stop the tool to avoid injury. | State the hazard, the consequence and the action to avoid it, in that order. |
| Guideline |  |  | Put each safety statement before the step it applies to. | Error |  | Step 1: Remove the battery pack. WARNING: The tool can start unexpectedly. | WARNING: The tool can start unexpectedly. Step 1: Remove the battery pack. | Put a safety statement before the step it applies to, never after. |
| Guideline |  |  | Use must for mandatory actions and do not use should in safety statements. | Error |  | WARNING: You should remove the battery pack before servicing. | WARNING: You must remove the battery pack before servicing. | Use "must" for mandatory actions. Do not use "should" in a safety statement. |
| Guideline |  |  | Use may only to express permission; use can to express ability. | Error |  | You may use the tool to cut metal. | You can use the tool to cut metal. | Do not use "may" to mean "can". Reserve "may" for permission. |
| Guideline |  |  | Put SI units first and imperial units in parentheses. | Warning |  | The bolt is 1 in (25 mm) long. | The bolt is 25 mm (1 in) long. | SI units first, with imperial in parentheses: 25 mm (1 in). |
| Pattern | \b\d+(?:\.\d+)?(?:V\|mm\|kg\|Nm\|Ah)\b | Add a space between the value and unit. |  | Warning |  | The pack weighs 18V. | The pack weighs 18 V. | Leave a space between a value and its unit: 18 V, not 18V. The same applies to mm, kg, Nm and Ah. |
| Pattern | \bN-m\b | Nm |  | Error |  | Apply 12 N-m of torque. | Apply 12 Nm of torque. | Write torque in Nm. Do not use "N-m" or "N·m". |
| Pattern | \bN·m\b | Nm |  | Error |  | Apply 12 N·m of torque. | Apply 12 Nm of torque. | Write torque in Nm. Do not use "N-m" or "N·m". |
| Term | RPM | rpm |  | Warning |  | Set the speed to 2,000 RPM. | Set the speed to 2,000 rpm. | Write "rpm" in lowercase. Not "RPM". |
| Pattern | \b\d+\s*[-–—]\s*\d+\b | to |  | Error |  | Set the range to 5-10 mm. | Set the range to 5 to 10 mm. | Write ranges with "to" (5 to 10 mm), never with a hyphen or dash between the numbers. |
| Pattern | \b\d+,\d+\b | . |  | Warning |  | The clearance is 2,5 mm. | The clearance is 2.5 mm. | Use a decimal point, not a decimal comma. |
| Term | Bitlock, bitlock, Bit Lock | BitLock |  | Error |  | Install the Bitlock chuck. | Install the BitLock chuck. | - BitLock (the chuck system) |
| Term | Torqsense, torqsense, Torq Sense | TorqSense |  | Error |  | Check the Torqsense setting. | Check the TorqSense setting. | - TorqSense (the electronic clutch) |
| Term | Powercell, powercell, Power Cell | PowerCell |  | Error |  | Install the Powercell battery pack. | Install the PowerCell battery pack. | - PowerCell (battery packs) |
| Term | Quick Release, Quick-Release | QuickRelease |  | Error |  | Press the Quick Release button. | Press the QuickRelease button. | - QuickRelease, one word |
| Pattern | \bKT(?:\s)?\d{5}\b | KT- followed by five digits |  | Error |  | Install part KT04821. | Install part KT-04821. | Never "KT04821" or "KT 04821". |
| Guideline |  |  | Write common part names in lowercase. | Warning |  | Attach the Side handle. | Attach the side handle. | Common part names are lowercase: trigger, side handle, belt clip. |
| Word | accumulator | battery pack |  | Warning |  | Replace the accumulator. | Replace the battery pack. | \| battery pack \| accumulator \| |
| Word | charging unit | charger |  | Warning |  | Connect the charging unit. | Connect the charger. | \| charger \| charging unit \| |
| Word | on/off button | power switch |  | Warning |  | Press the on/off button. | Press the power switch. | \| power switch \| on/off button \| |
| Word | unplug from the tool | disconnect |  | Warning |  | Unplug the battery pack from the tool. | Disconnect the battery pack. | \| disconnect \| unplug from the tool \| |
| Word | screw down | tighten |  | Warning |  | Screw down the bolt. | Tighten the bolt. | \| tighten \| screw down \| |
| Guideline |  |  | Use loosen instead of unscrew when the fastener stays in place. | Warning |  | Unscrew the fastener without removing it. | Loosen the fastener without removing it. | \| loosen \| unscrew (when the fastener stays in place) \| |
| Word | grease gun product | lubricant |  | Warning |  | Apply the grease gun product to the gears. | Apply the lubricant to the gears. | \| lubricant \| grease gun product \| |
| Guideline |  |  | Use make sure instead of ensure or insure in procedures. | Warning | Insure means to provide insurance. | Ensure that the battery pack is secure. | Make sure that the battery pack is secure. | "Insure" means to provide insurance. Write "make sure" instead of "ensure" or "insure" in procedures. |
| Guideline |  |  | Include only one action in each step. | Warning |  | Step 1: Press the switch and pull the trigger. | Step 1: Press the switch. Step 2: Pull the trigger. | One action per step. |
| Guideline |  |  | Begin each step with a verb. | Warning |  | Step 1: The battery pack is removed. | Step 1: Remove the battery pack. | Begin each step with a verb. |
| Guideline |  |  | State the needed tool and its size before the action. | Warning |  | Tighten the bolt with a wrench. | Use a 10 mm wrench to tighten the bolt. | State the tool and its size before the action where one is needed. |
| Pattern | \bfig\.\s*\d+\b | Figure |  | Warning |  | Refer to fig. 3 for the assembly. | Refer to Figure 3 for the assembly. | Refer to figures as "Figure 3", not "fig. 3" or "Fig 3". |
| Pattern | \bFig\s+\d+\b | Figure |  | Warning |  | Refer to Fig 3 for the assembly. | Refer to Figure 3 for the assembly. | Refer to figures as "Figure 3", not "fig. 3" or "Fig 3". |
| Guideline |  |  | Refer to text by its numbered section or figure, not as above or below. | Error |  | See the instructions above. | See Section 6.1. | Do not refer to text as "above" or "below". Refer to the numbered section or figure. |
```