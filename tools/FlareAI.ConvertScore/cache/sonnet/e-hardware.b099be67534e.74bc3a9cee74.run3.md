```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline | | | Write safety signal words in capitals. | Warning | | Warning: Disconnect the battery pack before service. | WARNING: Disconnect the battery pack before service. | Safety signal words are written in capitals: DANGER, WARNING, CAUTION, NOTICE. |
| Guideline | | | State the hazard, the consequence and the action to avoid it, in that order. | Warning | | WARNING: Keep hands clear. The bit spins at high speed. Contact can cause cuts. | WARNING: The bit spins at high speed. Contact can cause cuts. Keep hands clear. | State the hazard, the consequence and the action to avoid it, in that order. |
| Guideline | | | Put a safety statement before the step it applies to, never after. | Error | | Remove the bit. WARNING: Disconnect the battery pack first. | WARNING: Disconnect the battery pack first. Remove the bit. | Put a safety statement before the step it applies to, never after. |
| Guideline | | | Use "must" for mandatory actions. | Warning | | WARNING: Operators have to wear eye protection. | WARNING: Operators must wear eye protection. | Use "must" for mandatory actions. |
| Guideline | | | Avoid "should" in a safety statement. | Warning | | WARNING: You should wear eye protection. | WARNING: You must wear eye protection. | Do not use "should" in a safety statement. |
| Guideline | | | Use "may" only to give permission, not to mean "can". | Warning | | The tool may overheat after long use. | The tool can overheat after long use. | Do not use "may" to mean "can". |
| Guideline | | | Give SI units first, with imperial units in parentheses. | Warning | | Drill to a depth of 1 in (25 mm). | Drill to a depth of 25 mm (1 in). | SI units first, with imperial in parentheses: 25 mm (1 in). |
| Pattern | \d(V\|mm\|kg\|Nm\|Ah)\b | | | Warning | | Use an 18V battery pack. | Use an 18 V battery pack. | Leave a space between a value and its unit: 18 V, not 18V. |
| Pattern | \bN[-·]m\b | Nm | | Warning | | Tighten the screw to 12 N-m. | Tighten the screw to 12 Nm. | Do not use "N-m" or "N·m". |
| Term | RPM | rpm | | Warning | | The motor runs at 600 RPM. | The motor runs at 600 rpm. | Write "rpm" in lowercase. |
| Pattern | \d\s?[-–—]\s?\d | | | Error | | Drill a 5-10 mm hole. | Drill a 5 to 10 mm hole. | Write ranges with "to" (5 to 10 mm), never with a hyphen or dash between the numbers. |
| Pattern | \d,\d{1,2}\b | | | Warning | | Use a 1,5 mm bit. | Use a 1.5 mm bit. | Use a decimal point, not a decimal comma. |
| Term | Bitlock, Bit Lock, Bit-Lock | BitLock | | Error | | Fit the Bitlock chuck. | Fit the BitLock chuck. | The following are trade names and must be written exactly: |
| Term | Torqsense, Torq Sense, Torq-Sense | TorqSense | | Error | | Set the Torqsense clutch to level 3. | Set the TorqSense clutch to level 3. | The following are trade names and must be written exactly: |
| Term | Powercell, Power Cell, Power-Cell | PowerCell | | Error | | Insert the Powercell into the handle. | Insert the PowerCell into the handle. | The following are trade names and must be written exactly: |
| Term | Quickrelease, Quick Release, Quick-Release | QuickRelease | | Error | | Press the Quick Release lever. | Press the QuickRelease lever. | The following are trade names and must be written exactly: |
| Pattern | \bKT-(\d{1,4}\|\d{6,})\b | | | Warning | | Order part KT-4821. | Order part KT-04821. | Write part numbers as KT- followed by five digits, for example KT-04821. |
| Pattern | \bKT\s?\d{5}\b | | | Error | | Order part KT04821. | Order part KT-04821. | Never "KT04821" or "KT 04821". |
| Guideline | | | Write common part names in lowercase. | Warning | | Pull the Trigger to start the motor. | Pull the trigger to start the motor. | Common part names are lowercase: trigger, side handle, belt clip. |
| Word | accumulator | battery pack | | Warning | | Charge the accumulator before use. | Charge the battery pack before use. | \| battery pack \| accumulator \| |
| Word | charging unit | charger | | Warning | | Connect the charging unit to the mains. | Connect the charger to the mains. | \| charger \| charging unit \| |
| Pattern | \bon/off\sbutton\b | power switch | | Warning | | Press the on/off button to start. | Press the power switch to start. | \| power switch \| on/off button \| |
| Word | unplug from the tool | disconnect | | Warning | | Stop the motor, then unplug from the tool. | Stop the motor, then disconnect. | \| disconnect \| unplug from the tool \| |
| Word | screw down | tighten | | Warning | | Screw down the retaining nut. | Tighten the retaining nut. | \| tighten \| screw down \| |
| Guideline | | | Use "loosen" instead of "unscrew" when the fastener stays in place. | Warning | | Unscrew the cover screws one turn. | Loosen the cover screws one turn. | \| loosen \| unscrew (when the fastener stays in place) \| |
| Word | grease gun product | lubricant | | Warning | | Apply the grease gun product to the gear. | Apply the lubricant to the gear. | \| lubricant \| grease gun product \| |
| Guideline | | | Write "make sure" instead of "ensure" in procedures. | Warning | | Ensure that the switch is off. | Make sure that the switch is off. | Write "make sure" instead of "ensure" or "insure" in procedures. |
| Guideline | | | Write "make sure" instead of "insure" in procedures. | Warning | Insure means to provide insurance. | Insure that the switch is off. | Make sure that the switch is off. | Write "make sure" instead of "ensure" or "insure" in procedures. |
| Guideline | | | Write one action per step. | Warning | | Remove the cover and clean the vent. | Remove the cover. | One action per step. |
| Guideline | | | Begin each step with a verb. | Warning | | The cover must be removed. | Remove the cover. | Begin each step with a verb. |
| Guideline | | | State the tool and its size before the action where one is needed. | Warning | | Remove the screws with a screwdriver. | With a T20 screwdriver, remove the screws. | State the tool and its size before the action where one is needed. |
| Pattern | \b[Ff]ig\.?\s?\d | Figure | | Warning | | See fig. 3 for the layout. | See Figure 3 for the layout. | Refer to figures as "Figure 3", not "fig. 3" or "Fig 3". |
| Guideline | | | Refer to the numbered section or figure, not to text as "above" or "below". | Warning | | See the instructions above. | See section 6.2. | Do not refer to text as "above" or "below". |
```