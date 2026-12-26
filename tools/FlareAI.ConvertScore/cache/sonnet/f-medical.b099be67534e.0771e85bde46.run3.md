```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Word | shall | must |  | Warning |  | The clinician shall press Start. | The clinician must press Start. | "Shall" is not used in user-facing text. |
| Guideline |  |  | Use contraindication, warning, caution and note only with their ISO 15223 meanings. | Warning |  | Note: Do not use the pump with neonates. | Contraindication: Do not use the pump with neonates. | Do not interchange them. |
| Guideline |  |  | Use a warning only for harm to a person. | Warning |  | Warning: Fluid may damage the pump. | Caution: Fluid may damage the pump. | A warning concerns harm to a person. |
| Guideline |  |  | Use a caution only for damage to the device. | Warning |  | Caution: An air bubble may injure the patient. | Warning: An air bubble may injure the patient. | A caution concerns damage to the device. |
| Guideline |  |  | Call the person connected to the pump the patient, not the subject. | Warning |  | Check the infusion site on the subject. | Check the infusion site on the patient. | Do not use "subject" or "case". |
| Guideline |  |  | Call the person connected to the pump the patient, not the case. | Warning |  | Check the infusion site of the case. | Check the infusion site on the patient. | Do not use "subject" or "case". |
| Guideline |  |  | Call the person operating the pump the clinician, and use user only in user interface. | Warning |  | The user must press Start. | The clinician must press Start. | Do not use "user" in IFU text. |
| Word | IV line | infusion set |  | Warning |  | Prime the IV line before use. | Prime the infusion set before use. | Use "infusion set", not "IV line" or "tubing set". |
| Word | tubing set | infusion set |  | Warning |  | Prime the tubing set before use. | Prime the infusion set before use. | Use "infusion set", not "IV line" or "tubing set". |
| Word | blockage | occlusion |  | Warning |  | The pump detected a blockage. | The pump detected an occlusion. | Use "occlusion", not "blockage". |
| Guideline |  |  | Use press for hard keys and touch for the touchscreen. | Warning |  | Press the Start icon on the touchscreen. | Touch the Start icon on the touchscreen. | Use "press" for hard keys and "touch" for the touchscreen. |
| Word | click |  |  | Warning |  | Click Start to begin. | Touch Start to begin. | Do not use "click" or "tap". |
| Word | tap |  |  | Warning |  | Tap Start to begin. | Touch Start to begin. | Do not use "click" or "tap". |
| Word | power brick | battery charger |  | Warning |  | Connect the power brick to the mains. | Connect the battery charger to the mains. | Use "battery charger", not "power brick". |
| Guideline |  |  | Avoid describing any function as safe. | Warning |  | The bolus function is safe. | The bolus function delivers the programmed dose. | Do not use "safe" or "harmless" to describe any function. |
| Word | harmless |  |  | Warning |  | The alarm function is harmless. | The alarm function sounds when the pump stops. | Do not use "safe" or "harmless" to describe any function. |
| Word | always works |  |  | Warning |  | The occlusion alarm always works. | The occlusion alarm sounds when the pump detects an occlusion. | Do not use "always works", "fail-proof" or "error-free". |
| Word | fail-proof |  |  | Warning |  | The pump is fail-proof. | The pump has an occlusion alarm. | Do not use "always works", "fail-proof" or "error-free". |
| Word | error-free |  |  | Warning |  | The dose library is error-free. | The dose library checks each entered dose against limits. | Do not use "always works", "fail-proof" or "error-free". |
| Pattern | \b\d+\.\d*0\b |  |  | Error |  | Infuse 5.0 mg over one hour. | Infuse 5 mg over one hour. | Never use a trailing zero after a decimal point (write 5 mg, not 5.0 mg). |
| Pattern | \B\.\d |  |  | Warning |  | Draw up .5 mL. | Draw up 0.5 mL. | Always use a leading zero before a decimal point (0.5 mL, not .5 mL). |
| Term | ml | mL |  | Warning |  | Draw up 5 ml. | Draw up 5 mL. | Write "mL" for millilitre, not "ml" or "cc". |
| Word | cc | mL |  | Warning |  | Draw up 5 cc. | Draw up 5 mL. | Write "mL" for millilitre, not "ml" or "cc". |
| Word | ug | mcg |  | Warning |  | Give 50 ug. | Give 50 mcg. | Do not use "µg" or "ug". |
| Pattern | [µμ]g\b | mcg |  | Warning |  | Give 50 µg. | Give 50 mcg. | Do not use "µg" or "ug". |
| Word | U | units |  | Error |  | Give 10 U of insulin. | Give 10 units of insulin. | Never abbreviate it as "U" or "IU". |
| Word | IU | units |  | Error |  | Give 10 IU of insulin. | Give 10 units of insulin. | Never abbreviate it as "U" or "IU". |
| Pattern | \d(mL\|ml\|mcg\|mg\|units)\b |  |  | Warning |  | Give 5mg daily. | Give 5 mg daily. | Place a space between a number and its unit. |
| Pattern | \b[mM][lL]/hr\b | mL/h |  | Warning |  | Set the rate to 5 mL/hr. | Set the rate to 5 mL/h. | Infusion rates are written as mL/h, not mL/hr or ml per hour. |
| Word | ml per hour | mL/h |  | Warning |  | Set the rate to 5 ml per hour. | Set the rate to 5 mL/h. | Infusion rates are written as mL/h, not mL/hr or ml per hour. |
| Term | Meridian MX3 pump, Meridian MX 3 Pump, Meridian MX-3 Pump | Meridian MX3 Pump |  | Warning |  | Clean the Meridian MX3 pump. | Clean the Meridian MX3 Pump. | The device is the Meridian MX3 Pump. |
| Term | Guardrate, Guard Rate | GuardRate |  | Warning |  | Open the Guardrate library. | Open the GuardRate library. | The dose library software is GuardRate. |
| Term | Docksure, Dock Sure | DockSure |  | Warning |  | Place the pump in the Docksure. | Place the pump in the DockSure. | The charging cradle is DockSure. |
| Guideline |  |  | Omit articles and plurals from product names in headings. | Warning |  | Cleaning the DockSure | Cleaning DockSure | Do not add articles or plurals to product names in headings. |
| Guideline |  |  | Limit each step to one action and, where relevant, its result. | Suggestion |  | Press Start, wait for the alarm and then close the door. | Press Start. The pump begins the infusion. | Limit each step to one action and, where relevant, its result. |
| Word | if necessary |  |  | Suggestion |  | Replace the set if necessary. | Replace the set if it is damaged. | Avoid "if necessary"; state the condition that makes the step necessary. |
| Guideline |  |  | Avoid abbreviations that are not listed in the glossary. | Suggestion |  | Set the KVO rate. | Set the keep-vein-open rate. | Avoid abbreviations not listed in the glossary. |
```