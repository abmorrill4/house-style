```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Word | shall | must |  | Warning |  | The clinician shall press Start. | The clinician must press Start. | "Shall" is not used in user-facing text. |
| Guideline |  |  | Use contraindication, warning, caution and note only with their ISO 15223 meanings. | Warning |  | Caution: Do not use this pump on patients with an allergy to the drug. | Contraindication: Do not use this pump on patients with an allergy to the drug. | Do not interchange them. |
| Guideline |  |  | Use a warning only for harm to a person. | Warning |  | Warning: Dropping the pump can damage the casing. | Caution: Dropping the pump can damage the casing. | A warning concerns harm to a person. |
| Guideline |  |  | Use a caution only for damage to the device. | Warning |  | Caution: A free flow can harm the patient. | Warning: A free flow can harm the patient. | A caution concerns damage to the device. |
| Word | subject | patient |  | Warning |  | The subject must stay still during the infusion. | The patient must stay still during the infusion. | Do not use "subject" or "case". |
| Word | case | patient |  | Warning |  | Check that the case is connected to the pump. | Check that the patient is connected to the pump. | Do not use "subject" or "case". |
| Guideline |  |  | Use clinician instead of user in IFU text, except in the term user interface. | Warning |  | The user must press Start. | The clinician must press Start. | Do not use "user" in IFU text. |
| Word | IV line | infusion set |  | Warning |  | Connect the IV line to the pump. | Connect the infusion set to the pump. | Use "infusion set", not "IV line" or "tubing set". |
| Word | tubing set | infusion set |  | Warning |  | Connect the tubing set to the pump. | Connect the infusion set to the pump. | Use "infusion set", not "IV line" or "tubing set". |
| Word | blockage | occlusion |  | Warning |  | The pump alarms when it detects a blockage. | The pump alarms when it detects an occlusion. | Use "occlusion", not "blockage". |
| Guideline |  |  | Use press for hard keys and touch for the touchscreen. | Warning |  | Touch the Start key on the keypad. | Press the Start key on the keypad. | Use "press" for hard keys and "touch" for the touchscreen. |
| Word | click, tap |  |  | Warning |  | Tap Start on the screen. | Touch Start on the screen. | Do not use "click" or "tap". |
| Word | power brick | battery charger |  | Warning |  | Connect the power brick to the mains. | Connect the battery charger to the mains. | Use "battery charger", not "power brick". |
| Guideline |  |  | Avoid describing any function as safe or harmless. | Warning |  | The dose lock is a safe function. | The dose lock prevents changes to the dose. | Do not use "safe" or "harmless" to describe any function. |
| Word | always works, fail-proof, error-free |  |  | Warning |  | The alarm always works. | The alarm sounds when an occlusion is detected. | Do not use "always works", "fail-proof" or "error-free". |
| Pattern | \b\d+\.\d*0\b |  |  | Error |  | Infuse 5.0 mg of the drug. | Infuse 5 mg of the drug. | Never use a trailing zero after a decimal point (write 5 mg, not 5.0 mg). |
| Pattern | (?<!\d)\.\d |  |  | Warning |  | Flush with .5 mL of saline. | Flush with 0.5 mL of saline. | Always use a leading zero before a decimal point (0.5 mL, not .5 mL). |
| Term | ml | mL |  | Warning |  | Flush with 5 ml of saline. | Flush with 5 mL of saline. | Write "mL" for millilitre, not "ml" or "cc". |
| Word | cc | mL |  | Warning |  | Flush with 5 cc of saline. | Flush with 5 mL of saline. | Write "mL" for millilitre, not "ml" or "cc". |
| Pattern | [µμ]g | mcg |  | Warning |  | Give 50 µg of the drug. | Give 50 mcg of the drug. | Do not use "µg" or "ug". |
| Word | ug | mcg |  | Warning |  | Give 50 ug of the drug. | Give 50 mcg of the drug. | Do not use "µg" or "ug". |
| Word | U | units |  | Error |  | Give 10 U of insulin. | Give 10 units of insulin. | Never abbreviate it as "U" or "IU". |
| Word | IU | units |  | Error |  | Give 10 IU of insulin. | Give 10 units of insulin. | Never abbreviate it as "U" or "IU". |
| Pattern | \d(?:mg\|mcg\|mL\|units)\b |  |  | Warning |  | Give 5mg of the drug. | Give 5 mg of the drug. | Place a space between a number and its unit. |
| Pattern | \b[mM][lL]/hr\b | mL/h |  | Warning |  | Set the rate to 25 mL/hr. | Set the rate to 25 mL/h. | Infusion rates are written as mL/h, not mL/hr or ml per hour. |
| Word | ml per hour | mL/h |  | Warning |  | Set the rate to 25 ml per hour. | Set the rate to 25 mL/h. | Infusion rates are written as mL/h, not mL/hr or ml per hour. |
| Term | Meridian MX3 pump, Meridian MX-3 Pump, Meridian MX 3 Pump | Meridian MX3 Pump |  | Warning |  | Place the Meridian MX3 pump on a flat surface. | Place the Meridian MX3 Pump on a flat surface. | The device is the Meridian MX3 Pump. |
| Term | Guardrate, Guard Rate | GuardRate |  | Warning |  | Open Guardrate to select a dose. | Open GuardRate to select a dose. | The dose library software is GuardRate. |
| Term | Docksure, Dock Sure | DockSure |  | Warning |  | Place the pump in the Docksure. | Place the pump in the DockSure. | The charging cradle is DockSure. |
| Guideline |  |  | Omit articles and plurals from product names in headings. | Warning |  | The heading reads Cleaning the DockSure. | The heading reads Cleaning DockSure. | Do not add articles or plurals to product names in headings. |
| Guideline |  |  | Limit each step to one action and, where relevant, its result. | Suggestion |  | Close the door, press Start and check the rate. | Close the door. | Limit each step to one action and, where relevant, its result. |
| Word | if necessary |  |  | Suggestion |  | Replace the filter if necessary. | Replace the filter if it is clogged. | Avoid "if necessary"; state the condition that makes the step necessary. |
| Guideline |  |  | Avoid abbreviations that are not listed in the glossary. | Suggestion |  | Check the PSU before use. | Check the power supply before use. | Avoid abbreviations not listed in the glossary. |
```