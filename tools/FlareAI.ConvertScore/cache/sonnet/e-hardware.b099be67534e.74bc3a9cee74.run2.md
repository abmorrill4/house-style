```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Write safety signal words in capitals: DANGER, WARNING, CAUTION, NOTICE. | Warning |  | Warning: Disconnect the battery pack before cleaning. | WARNING: Disconnect the battery pack before cleaning. | Safety signal words are written in capitals: DANGER, WARNING, CAUTION, NOTICE. |
| Guideline |  |  | State the hazard, then the consequence, then the action to avoid it. | Warning |  | WARNING: Wear gloves to avoid cuts from the sharp blade. | WARNING: The blade is sharp and can cut you. Wear gloves. | State the hazard, the consequence and the action to avoid it, in that order. |
| Guideline |  |  | Put each safety statement before the step it applies to. | Error |  | Press the trigger. WARNING: Keep hands clear. | WARNING: Keep hands clear. Press the trigger. | Put a safety statement before the step it applies to, never after. |
| Guideline |  |  | Use "must" for mandatory actions. | Warning |  | Operators need to wear eye protection. | Operators must wear eye protection. | Use "must" for mandatory actions. |
| Guideline |  |  | Avoid "should" in a safety statement. | Warning |  | WARNING: You should disconnect the battery pack. | WARNING: You must disconnect the battery pack. | Do not use "should" in a safety statement. |
| Guideline |  |  | Use "may" only to give permission, not to mean "can". | Warning |  | The tool may overheat during long use. | The tool can overheat during long use. | Do not use "may" to mean "can". |
| Guideline |  |  | Give SI units first, with imperial units in parentheses. | Warning |  | Drill a hole 1 in (25 mm) deep. | Drill a hole 25 mm (1 in) deep. | SI units first, with imperial in parentheses: 25 mm (1 in). |
| Pattern | \b\d+(V\|mm\|kg\|Nm\|Ah)\b |  |  | Warning |  | Use an 18V battery pack. | Use an 18 V battery pack. | Leave a space between a value and its unit: 18 V, not 18V. |
| Pattern | N-m | Nm |  | Warning |  | Tighten to 5 N-m. | Tighten to 5 Nm. | Do not use "N-m" or "N·m". |
| Pattern | N·m | Nm |  | Warning |  | Tighten to 5 N·m. | Tighten to 5 Nm. | Do not use "N-m" or "N·m". |
| Term | RPM | rpm |  | Warning |  | Set the speed to 500 RPM. | Set the speed to 500 rpm. | Write "rpm" in lowercase. |
| Pattern | \d\s*[-–—]\s*\d |  |  | Error |  | Drill a hole of 5-10 mm. | Drill a hole of 5 to 10 mm. | Write ranges with "to" (5 to 10 mm), never with a hyphen or dash between the numbers. |
| Pattern | \b\d+,\d{1,2}\b\|\b0,\d+\b | Use a decimal point |  | Warning |  | Drill a 2,5 mm hole. | Drill a 2.5 mm hole. | Use a decimal point, not a decimal comma. |
| Term | Bitlock, Bit-Lock, Bit Lock | BitLock |  | Error | They are trade names. | Insert the bit into the Bitlock chuck. | Insert the bit into the BitLock chuck. | The following are trade names and must be written exactly: |
| Term | Torqsense, Torq-Sense, Torq Sense | TorqSense |  | Error | They are trade names. | Adjust the Torqsense clutch. | Adjust the TorqSense clutch. | The following are trade names and must be written exactly: |
| Term | Powercell, Power-Cell, Power Cell | PowerCell |  | Error | They are trade names. | Charge the Powercell. | Charge the PowerCell. | The following are trade names and must be written exactly: |
| Term | Quick Release, Quick-Release, Quickrelease | QuickRelease |  | Error | They are trade names. | Press the Quick Release button. | Press the QuickRelease button. | The following are trade names and must be written exactly: |
| Pattern | \bKT\s?\d{5}\b | KT- followed by five digits |  | Error |  | Order part KT04821. | Order part KT-04821. | Never "KT04821" or "KT 04821". |
| Pattern | \bKT-\d{1,4}\b\|\bKT-\d{6,}\b | KT- followed by five digits |  | Warning |  | Order part KT-482. | Order part KT-04821. | Write part numbers as KT- followed by five digits, for example KT-04821. |
| Guideline |  |  | Write common part names in lowercase: trigger, side handle, belt clip. | Warning |  | Press the Trigger to start the tool. | Press the trigger to start the tool. | Common part names are lowercase: trigger, side handle, belt clip. |
| Word | accumulator | battery pack |  | Warning |  | Remove the accumulator from the tool. | Remove the battery pack from the tool. | \| battery pack \| accumulator \| |
| Word | charging unit | charger |  | Warning |  | Connect the charging unit to the mains. | Connect the charger to the mains. | \| charger \| charging unit \| |
| Pattern | \bon/off\sbutton\b | power switch |  | Warning |  | Press the on/off button. | Press the power switch. | \| power switch \| on/off button \| |
| Word | unplug from the tool | disconnect |  | Warning |  | Always unplug from the tool before cleaning. | Always disconnect before cleaning. | \| disconnect \| unplug from the tool \| |
| Word | screw down | tighten |  | Warning |  | Next, screw down the bolt. | Next, tighten the bolt. | \| tighten \| screw down \| |
| Guideline |  |  | Write "loosen" instead of "unscrew" when the fastener stays in place. | Warning |  | Unscrew the clamp screw slightly until the clip moves. | Loosen the clamp screw slightly until the clip moves. | \| loosen \| unscrew (when the fastener stays in place) \| |
| Word | grease gun product | lubricant |  | Warning |  | Apply the grease gun product to the gear. | Apply the lubricant to the gear. | \| lubricant \| grease gun product \| |
| Guideline |  |  | Write "make sure" instead of "ensure" in procedures. | Warning |  | Ensure that the battery pack is removed. | Make sure that the battery pack is removed. | Write "make sure" instead of "ensure" or "insure" in procedures. |
| Guideline |  |  | Write "make sure" instead of "insure" in procedures. | Warning | Insure means to provide insurance. | Insure that the battery pack is removed. | Make sure that the battery pack is removed. | Write "make sure" instead of "ensure" or "insure" in procedures. |
| Guideline |  |  | Write one action in each step. | Warning |  | Remove the cover and disconnect the battery pack. | Remove the cover. | One action per step. |
| Guideline |  |  | Begin each step with a verb. | Warning |  | The cover must be removed. | Remove the cover. | Begin each step with a verb. |
| Guideline |  |  | State the tool and its size before the action where one is needed. | Warning |  | Remove the screws with a screwdriver, size PH2. | Using a PH2 screwdriver, remove the screws. | State the tool and its size before the action where one is needed. |
| Pattern | \b[Ff]ig\.?\s\d | Figure |  | Warning |  | See fig. 3 for the layout. | See Figure 3 for the layout. | Refer to figures as "Figure 3", not "fig. 3" or "Fig 3". |
| Guideline |  |  | Refer to the numbered section or figure instead of "above" or "below". | Warning |  | Use the torque given above. | Use the torque given in Section 3.3. | Do not refer to text as "above" or "below". |
```