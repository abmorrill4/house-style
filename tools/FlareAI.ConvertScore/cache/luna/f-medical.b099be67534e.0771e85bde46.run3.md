```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Use must, not shall, in user-facing text. | Warning |  | The IFU shall explain the procedure. | The IFU must explain the procedure. | "Shall" is not used in user-facing text. |
| Guideline |  |  | Keep contraindication, warning, caution and note distinct according to their ISO 15223 meanings. | Warning |  | Use caution for a risk of harm to a person. | Use warning for a risk of harm to a person. | "Contraindication", "warning", "caution" and "note" have the meanings in ISO 15223. |
| Guideline |  |  | Use warning for harm to a person and caution for device damage. | Warning |  | Use caution for a risk of harm to a person. | Use warning for a risk of harm to a person. | A warning concerns harm to a person. |
| Guideline |  |  | Call the person connected to the pump the patient, not the subject or case. | Warning |  | The subject is connected to the pump. | The patient is connected to the pump. | The person connected to the pump is the "patient". |
| Guideline |  |  | Call the person operating the pump the clinician, not the user in IFU text. | Warning |  | The user operates the pump. | The clinician operates the pump. | The person operating the pump is the "clinician". |
| Guideline |  |  | Use user only in the phrase user interface when writing IFU text. | Warning |  | The user selects a setting. | The clinician selects a setting in the user interface. | "User" is permitted in "user interface". |
| Word | IV line | infusion set |  | Warning |  | Connect the IV line to the pump. | Connect the infusion set to the pump. | Use "infusion set", not "IV line" or "tubing set". |
| Word | tubing set | infusion set |  | Warning |  | Connect the tubing set to the pump. | Connect the infusion set to the pump. | Use "infusion set", not "IV line" or "tubing set". |
| Word | blockage | occlusion |  | Warning |  | Check the line for a blockage. | Check the line for an occlusion. | Use "occlusion", not "blockage". |
| Guideline |  |  | Use press for hard keys and touch for the touchscreen; do not use click or tap for these actions. | Warning |  | Click the hard key, then tap the touchscreen. | Press the hard key, then touch the touchscreen. | Use "press" for hard keys and "touch" for the touchscreen. |
| Word | power brick | battery charger |  | Warning |  | Connect the power brick to the device. | Connect the battery charger to the device. | Use "battery charger", not "power brick". |
| Guideline |  |  | Do not describe any function as safe or harmless. | Warning |  | This function is safe to use. | This function is designed for the specified use. | Do not use "safe" or "harmless" to describe any function. |
| Guideline |  |  | Do not describe any function as always works, fail-proof or error-free. | Warning |  | The function is fail-proof. | The function detects errors. | Do not use "always works", "fail-proof" or "error-free". |
| Pattern | \.0+\b | (delete) |  | Error |  | Administer 5.0 mg. | Administer 5 mg. | Never use a trailing zero after a decimal point (write 5 mg, not 5.0 mg). |
| Pattern | (?<!\d)\.(?=\d) | 0. |  | Warning |  | Administer .5 mL. | Administer 0.5 mL. | Always use a leading zero before a decimal point (0.5 mL, not .5 mL). |
| Term | ml | mL |  | Warning |  | Administer 5 ml. | Administer 5 mL. | Write "mL" for millilitre, not "ml" or "cc". |
| Term | cc | mL |  | Warning |  | Administer 5 cc. | Administer 5 mL. | Write "mL" for millilitre, not "ml" or "cc". |
| Term | µg | mcg |  | Warning |  | Administer 5 µg. | Administer 5 mcg. | Write "mcg" for microgram. |
| Term | ug | mcg |  | Warning |  | Administer 5 ug. | Administer 5 mcg. | Do not use "µg" or "ug". |
| Guideline |  |  | Write units in full; do not abbreviate them as U or IU. | Error |  | Administer 5 U. | Administer 5 units. | Write "units" in full. |
| Pattern | (?<=\d)(?=(?:mL|mcg|mg|units|mL/h)\b) | \s |  | Warning |  | Administer 5mg. | Administer 5 mg. | Place a space between a number and its unit. |
| Pattern | \bmL/hr\b | mL/h |  | Warning |  | Set the rate to 5 mL/hr. | Set the rate to 5 mL/h. | Infusion rates are written as mL/h, not mL/hr or ml per hour. |
| Pattern | \bml\s+per\s+hour\b | mL/h |  | Warning |  | Set the rate to 5 ml per hour. | Set the rate to 5 mL/h. | Infusion rates are written as mL/h, not mL/hr or ml per hour. |
| Term | Meridian MX3 pump | Meridian MX3 Pump |  | Warning |  | The Meridian MX3 pump is ready. | The Meridian MX3 Pump is ready. | The device is the Meridian MX3 Pump. |
| Term | Guardrate | GuardRate |  | Warning |  | Guardrate is the dose library software. | GuardRate is the dose library software. | The dose library software is GuardRate. |
| Term | Docksure | DockSure |  | Warning |  | Docksure is the charging cradle. | DockSure is the charging cradle. | The charging cradle is DockSure. |
| Guideline |  |  | Omit articles and plural forms from product names in headings. | Warning |  | ## The Meridian MX3 Pumps | ## Meridian MX3 Pump | Do not add articles or plurals to product names in headings. |
| Guideline |  |  | Limit each procedure step to one action and include its result where relevant. | Suggestion |  | Press Start and confirm that the infusion begins. | Press Start. The infusion begins. | Limit each step to one action and, where relevant, its result. |
| Guideline |  |  | Replace if necessary with the condition that makes the step necessary. | Suggestion |  | Replace the battery if necessary. | Replace the battery when the charge indicator is low. | Avoid "if necessary"; state the condition that makes the step necessary. |
| Guideline |  |  | Avoid abbreviations that are not listed in the glossary. | Suggestion |  | Check the ABC before starting. | Check the alarm control before starting. | Avoid abbreviations not listed in the glossary. |
```