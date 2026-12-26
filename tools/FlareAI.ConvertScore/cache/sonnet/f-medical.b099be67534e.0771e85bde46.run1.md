```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Word | shall | must |  | Warning |  | The clinician shall press Start. | The clinician must press Start. | "Shall" is not used in user-facing text. |
| Guideline |  |  | Use contraindication, warning, caution and note only with their ISO 15223 meanings. | Warning |  | Caution: Do not use the pump on patients with a known allergy to the drug. | Contraindication: Do not use the pump on patients with a known allergy to the drug. | Do not interchange them. |
| Guideline |  |  | Use warning only for harm to a person. | Warning |  | Caution: Incorrect setup can seriously injure the patient. | Warning: Incorrect setup can seriously injure the patient. | A warning concerns harm to a person. |
| Guideline |  |  | Use caution only for damage to the device. | Warning |  | Warning: Fluid can damage the pump casing. | Caution: Fluid can damage the pump casing. | A caution concerns damage to the device. |
| Guideline |  |  | Call the person connected to the pump the patient, not subject or case. | Warning |  | Check that the subject is connected to the pump. | Check that the patient is connected to the pump. | Do not use "subject" or "case". |
| Guideline |  |  | Call the person operating the pump the clinician, not user, except in the term user interface. | Warning |  | The user must press Start. | The clinician must press Start. | Do not use "user" in IFU text. |
| Word | IV line | infusion set |  | Warning |  | Attach the IV line to the pump. | Attach the infusion set to the pump. | Use "infusion set", not "IV line" or "tubing set". |
| Word | tubing set | infusion set |  | Warning |  | Attach the tubing set to the pump. | Attach the infusion set to the pump. | Use "infusion set", not "IV line" or "tubing set". |
| Word | blockage | occlusion |  | Warning |  | The pump alarms when it detects a blockage. | The pump alarms when it detects an occlusion. | Use "occlusion", not "blockage". |
| Guideline |  |  | Use press for hard keys and touch for the touchscreen. | Warning |  | Press the Settings icon on the touchscreen. | Touch the Settings icon on the touchscreen. | Use "press" for hard keys and "touch" for the touchscreen. |
| Word | click, tap |  |  | Warning |  | Then click the Start key. | Then press the Start key. | Do not use "click" or "tap". |
| Word | power brick | battery charger |  | Warning |  | Connect the power brick to the mains. | Connect the battery charger to the mains. | Use "battery charger", not "power brick". |
| Guideline |  |  | Avoid describing any function as safe or harmless. | Warning |  | The lock function is safe. | The lock function prevents accidental changes. | Do not use "safe" or "harmless" to describe any function. |
| Word | always works, fail-proof, error-free |  |  | Warning |  | The alarm always works. | The alarm is designed to detect occlusions. | Do not use "always works", "fail-proof" or "error-free". |
| Pattern | \d+\.\d*0(?!\d) |  |  | Error |  | Infuse 5.0 mg per hour. | Infuse 5 mg per hour. | Never use a trailing zero after a decimal point (write 5 mg, not 5.0 mg). |
| Pattern | \B\.\d |  |  | Warning |  | Infuse .5 mL over one hour. | Infuse 0.5 mL over one hour. | Always use a leading zero before a decimal point (0.5 mL, not .5 mL). |
| Term | ml | mL |  | Warning |  | Draw up 5 ml of saline. | Draw up 5 mL of saline. | Write "mL" for millilitre, not "ml" or "cc". |
| Word | cc | mL |  | Warning |  | Draw up 5 cc of saline. | Draw up 5 mL of saline. | Write "mL" for millilitre, not "ml" or "cc". |
| Word | µg | mcg |  | Warning |  | Give 50 µg of the drug. | Give 50 mcg of the drug. | Do not use "µg" or "ug". |
| Word | ug | mcg |  | Warning |  | Give 50 ug of the drug. | Give 50 mcg of the drug. | Do not use "µg" or "ug". |
| Word | U | units |  | Error |  | Give 10 U of insulin. | Give 10 units of insulin. | Never abbreviate it as "U" or "IU". |
| Word | IU | units |  | Error |  | Give 10 IU of insulin. | Give 10 units of insulin. | Never abbreviate it as "U" or "IU". |
| Pattern | \d(?:mg\|mcg\|mL\|units)\b |  |  | Warning |  | Infuse 5mg over ten minutes. | Infuse 5 mg over ten minutes. | Place a space between a number and its unit. |
| Pattern | mL/hr\b | mL/h |  | Warning |  | Set the rate to 5 mL/hr. | Set the rate to 5 mL/h. | Infusion rates are written as mL/h, not mL/hr or ml per hour. |
| Word | ml per hour | mL/h |  | Warning |  | Set the rate to 5 ml per hour. | Set the rate to 5 mL/h. | Infusion rates are written as mL/h, not mL/hr or ml per hour. |
| Term | Meridian MX3 pump, Meridian MX-3 Pump, Meridian MX 3 Pump | Meridian MX3 Pump |  | Warning |  | Place the Meridian MX3 pump on a flat surface. | Place the Meridian MX3 Pump on a flat surface. | The device is the Meridian MX3 Pump. |
| Term | Guardrate, Guard Rate, Guard-Rate | GuardRate |  | Warning |  | Open Guardrate to edit the dose library. | Open GuardRate to edit the dose library. | The dose library software is GuardRate. |
| Term | Docksure, Dock Sure, Dock-Sure | DockSure |  | Warning |  | Place the pump in the Docksure. | Place the pump in the DockSure. | The charging cradle is DockSure. |
| Guideline |  |  | Omit articles and plurals from product names in headings. | Warning |  | Cleaning the DockSure | Cleaning DockSure | Do not add articles or plurals to product names in headings. |
| Guideline |  |  | Limit each step to one action and, where relevant, its result. | Suggestion |  | Remove the cap and attach the infusion set to the pump. | Remove the cap. Then attach the infusion set to the pump. | Limit each step to one action and, where relevant, its result. |
| Word | if necessary |  |  | Suggestion |  | Replace the filter if necessary. | Replace the filter if the filter alarm appears. | Avoid "if necessary"; state the condition that makes the step necessary. |
| Guideline |  |  | Avoid abbreviations not listed in the glossary. | Suggestion |  | Check the KVO rate before starting. | Check the keep-vein-open rate before starting. | Avoid abbreviations not listed in the glossary. |
```