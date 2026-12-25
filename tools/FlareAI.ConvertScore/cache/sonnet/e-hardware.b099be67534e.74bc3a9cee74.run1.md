```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Write safety signal words in capitals: DANGER, WARNING, CAUTION and NOTICE. | Warning |  | Danger: Hot surface can burn you. | DANGER: Hot surface can burn you. | Safety signal words are written in capitals: DANGER, WARNING, CAUTION, NOTICE. |
| Guideline |  |  | State the hazard, the consequence and the action to avoid it, in that order. | Warning |  | WARNING: Remove the battery pack to prevent injury. The blade can start unexpectedly. | WARNING: The blade can start unexpectedly and cause injury. Remove the battery pack. | State the hazard, the consequence and the action to avoid it, in that order. |
| Guideline |  |  | Put a safety statement before the step it applies to. | Error |  | Remove the battery pack. WARNING: The blade can start unexpectedly. | WARNING: The blade can start unexpectedly. Remove the battery pack. | Put a safety statement before the step it applies to, never after. |
| Guideline |  |  | Use must for mandatory actions. | Warning |  | WARNING: Operators need to wear eye protection. | WARNING: Operators must wear eye protection. | Use "must" for mandatory actions. |
| Guideline |  |  | Avoid should in safety statements. | Warning |  | WARNING: You should disconnect the battery pack. | WARNING: You must disconnect the battery pack. | Do not use "should" in a safety statement. |
| Guideline |  |  | Reserve may for permission and don't use it to mean can. | Warning |  | The motor may overheat during long use. | The motor can overheat during long use. | Do not use "may" to mean "can". |
| Guideline |  |  | Write SI units first, with imperial units in parentheses. | Warning |  | Drill a hole 1 in (25 mm) deep. | Drill a hole 25 mm (1 in) deep. | SI units first, with imperial in parentheses: 25 mm (1 in). |
| Pattern | \d(V\|mm\|kg\|Nm\|Ah)\b |  |  | Warning |  | Fit the 18V battery pack. | Fit the 18 V battery pack. | Leave a space between a value and its unit: 18 V, not 18V. |
| Pattern | N-m\|N·m | Nm |  | Warning |  | Tighten the screw to 12 N-m. | Tighten the screw to 12 Nm. | Do not use "N-m" or "N·m". |
| Term | RPM | rpm |  | Warning |  | Set the speed to 500 RPM. | Set the speed to 500 rpm. | Write "rpm" in lowercase. |
| Pattern | \d\s*[-–—]\s*\d |  |  | Error |  | Drill holes 5-10 mm deep. | Drill holes 5 to 10 mm deep. | Write ranges with "to" (5 to 10 mm), never with a hyphen or dash between the numbers. |
| Pattern | \d,\d{1,2}\b |  |  | Warning |  | Drill a hole 2,5 mm deep. | Drill a hole 2.5 mm deep. | Use a decimal point, not a decimal comma. |
| Term | Bitlock, Bit Lock | BitLock |  | Error |  | Clean the Bitlock chuck. | Clean the BitLock chuck. | The following are trade names and must be written exactly: |
| Term | Torqsense, Torq Sense | TorqSense |  | Error |  | Check the Torqsense clutch. | Check the TorqSense clutch. | The following are trade names and must be written exactly: |
| Term | Powercell, Power Cell | PowerCell |  | Error |  | Charge the Powercell before use. | Charge the PowerCell before use. | The following are trade names and must be written exactly: |
| Term | Quickrelease, Quick Release | QuickRelease |  | Error |  | Press the Quickrelease lever. | Press the QuickRelease lever. | The following are trade names and must be written exactly: |
| Pattern | \bKT-(\d{1,4}\|\d{6,})\b |  |  | Warning |  | Order part KT-0482. | Order part KT-04821. | Write part numbers as KT- followed by five digits, for example KT-04821. |
| Pattern | \bKT\s?\d{5}\b | KT- followed by five digits |  | Error |  | Order part KT04821. | Order part KT-04821. | Never "KT04821" or "KT 04821". |
| Guideline |  |  | Write common part names in lowercase, such as trigger, side handle and belt clip. | Warning |  | Pull the Trigger to start the tool. | Pull the trigger to start the tool. | Common part names are lowercase: trigger, side handle, belt clip. |
| Word | accumulator | battery pack |  | Warning |  | Charge the accumulator before use. | Charge the battery pack before use. | \| battery pack \| accumulator \| |
| Word | charging unit | charger |  | Warning |  | Plug in the charging unit. | Plug in the charger. | \| charger \| charging unit \| |
| Pattern | on/off\sbutton | power switch |  | Warning |  | Press the on/off button. | Press the power switch. | \| power switch \| on/off button \| |
| Word | unplug from the tool | disconnect |  | Warning |  | Unplug from the tool before cleaning. | Disconnect before cleaning. | \| disconnect \| unplug from the tool \| |
| Word | screw down | tighten |  | Warning |  | Then screw down the cover. | Then tighten the cover. | \| tighten \| screw down \| |
| Guideline |  |  | Use loosen instead of unscrew when the fastener stays in place. | Warning |  | Unscrew the clamp screw one turn. | Loosen the clamp screw one turn. | \| loosen \| unscrew (when the fastener stays in place) \| |
| Word | grease gun product | lubricant |  | Warning |  | Apply a grease gun product to the gears. | Apply a lubricant to the gears. | \| lubricant \| grease gun product \| |
| Guideline |  |  | Write make sure instead of ensure in procedures. | Warning |  | Ensure that the battery pack is fitted. | Make sure that the battery pack is fitted. | Write "make sure" instead of "ensure" or "insure" in procedures. |
| Guideline |  |  | Write make sure instead of insure in procedures. | Warning | Insure means to provide insurance. | Insure that the switch is off. | Make sure that the switch is off. | Write "make sure" instead of "ensure" or "insure" in procedures. |
| Guideline |  |  | Give each step one action. | Warning |  | Loosen the screw and remove the cover. | Loosen the screw. Then remove the cover. | One action per step. |
| Guideline |  |  | Begin each step with a verb. | Warning |  | The cover is removed. | Remove the cover. | Begin each step with a verb. |
| Guideline |  |  | State the tool and its size before the action where one is needed. | Warning |  | Loosen the screw with a hex key. | Use a 4 mm hex key to loosen the screw. | State the tool and its size before the action where one is needed. |
| Pattern | \b[Ff]ig\.?\s\d |  |  | Warning |  | See fig. 3 for the layout. | See Figure 3 for the layout. | Refer to figures as "Figure 3", not "fig. 3" or "Fig 3". |
| Guideline |  |  | Refer to the numbered section or figure instead of using above or below. | Warning |  | Use the torque setting described above. | Use the torque setting described in Section 3. | Do not refer to text as "above" or "below". |
```