```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Replace “shall” with “must” in user-facing text. | Warning |  | The clinician shall inspect the pump. | The clinician must inspect the pump. | 2.1 "Shall" is not used in user-facing text. Use "must". |
| Guideline |  |  | Use contraindication, warning, caution and note according to their distinct ISO 15223 meanings. | Warning |  | Use a caution for a risk of injury to a person. | Use a warning for a risk of injury to a person. | 2.2 "Contraindication", "warning", "caution" and "note" have the meanings in ISO 15223. Do not interchange them. |
| Guideline |  |  | Use a warning for harm to a person. | Warning |  | This warning describes possible damage to the device. | This caution describes possible damage to the device. | 2.3 A warning concerns harm to a person. |
| Guideline |  |  | Use a caution for damage to the device. | Warning |  | This caution describes possible harm to a person. | This warning describes possible harm to a person. | 2.3 A caution concerns damage to the device. |
| Guideline |  |  | Call the person connected to the pump the patient, not the subject. | Warning |  | The subject is connected to the pump. | The patient is connected to the pump. | 3.1 The person connected to the pump is the "patient". Do not use "subject" or "case". |
| Guideline |  |  | Call the person connected to the pump the patient, not the case. | Warning |  | The case is connected to the pump. | The patient is connected to the pump. | 3.1 The person connected to the pump is the "patient". Do not use "subject" or "case". |
| Guideline |  |  | Call the pump operator the clinician, and use user only in user interface. | Warning |  | The user operates the pump. | The clinician operates the pump. | 3.2 The person operating the pump is the "clinician". Do not use "user" in IFU text. "User" is permitted in "user interface". |
| Word | IV line | infusion set |  | Warning |  | Connect the IV line to the pump. | Connect the infusion set to the pump. | 3.3 Use "infusion set", not "IV line" or "tubing set". |
| Word | tubing set | infusion set |  | Warning |  | Connect the tubing set to the pump. | Connect the infusion set to the pump. | 3.3 Use "infusion set", not "IV line" or "tubing set". |
| Word | blockage | occlusion |  | Warning |  | The pump detected a blockage. | The pump detected an occlusion. | 3.4 Use "occlusion", not "blockage". |
| Guideline |  |  | Use press for hard keys and touch for the touchscreen; do not use click or tap for these actions. | Warning |  | Tap the hard key, then click the touchscreen. | Press the hard key, then touch the touchscreen. | 3.5 Use "press" for hard keys and "touch" for the touchscreen. Do not use "click" or "tap". |
| Word | power brick | battery charger |  | Warning |  | Connect the power brick to the cradle. | Connect the battery charger to the cradle. | 3.6 Use "battery charger", not "power brick". |
| Guideline |  |  | Avoid describing any function as safe or harmless. | Warning |  | This function is harmless. | This function is described in this section. | 3.7 Do not use "safe" or "harmless" to describe any function. |
| Word | always works | (delete) |  | Warning |  | This function always works. | This function works. | 3.8 Do not use "always works", "fail-proof" or "error-free". |
| Word | fail-proof | (delete) |  | Warning |  | The design is fail-proof. | The design is described in this section. | 3.8 Do not use "always works", "fail-proof" or "error-free". |
| Word | error-free | (delete) |  | Warning |  | The operation is error-free. | The operation is described in this section. | 3.8 Do not use "always works", "fail-proof" or "error-free". |
| Pattern | \b\d+\.\d*0\b | (delete) |  | Error |  | Administer 5.0 mg. | Administer 5 mg. | 4.1 Never use a trailing zero after a decimal point (write 5 mg, not 5.0 mg). |
| Pattern | \.\d+ | 0 followed by the decimal |  | Warning |  | Administer .5 mL. | Administer 0.5 mL. | 4.2 Always use a leading zero before a decimal point (0.5 mL, not .5 mL). |
| Term | ml | mL |  | Warning |  | Measure 5 ml of solution. | Measure 5 mL of solution. | 4.3 Write "mL" for millilitre, not "ml" or "cc". |
| Term | cc | mL |  | Warning |  | Measure 5 cc of solution. | Measure 5 mL of solution. | 4.3 Write "mL" for millilitre, not "ml" or "cc". |
| Term | µg | mcg |  | Warning |  | Administer 5 µg of the medicine. | Administer 5 mcg of the medicine. | 4.4 Write "mcg" for microgram. Do not use "µg" or "ug". |
| Term | ug | mcg |  | Warning |  | Administer 5 ug of the medicine. | Administer 5 mcg of the medicine. | 4.4 Write "mcg" for microgram. Do not use "µg" or "ug". |
| Term | U | units |  | Error |  | Administer 5 U. | Administer 5 units. | 4.5 Write "units" in full. Never abbreviate it as "U" or "IU". |
| Term | IU | units |  | Error |  | Administer 5 IU. | Administer 5 units. | 4.5 Write "units" in full. Never abbreviate it as "U" or "IU". |
| Pattern | \b\d+(?:\.\d+)?[A-Za-z]+\b |  |  | Warning |  | Administer 5mg. | Administer 5 mg. | 4.6 Place a space between a number and its unit. |
| Term | mL/hr | mL/h |  | Warning |  | Set the rate to 10 mL/hr. | Set the rate to 10 mL/h. | 4.7 Infusion rates are written as mL/h, not mL/hr or ml per hour. |
| Word | ml per hour | mL/h |  | Warning |  | Set the rate to 10 ml per hour. | Set the rate to 10 mL/h. | 4.7 Infusion rates are written as mL/h, not mL/hr or ml per hour. |
| Term | Meridian MX3 pump | Meridian MX3 Pump |  | Warning |  | The Meridian MX3 pump is ready. | The Meridian MX3 Pump is ready. | The device is the Meridian MX3 Pump. |
| Term | Guardrate | GuardRate |  | Warning |  | Guardrate stores the dose library. | GuardRate stores the dose library. | The dose library software is GuardRate. |
| Term | Docksure | DockSure |  | Warning |  | Place the pump in Docksure. | Place the pump in DockSure. | The charging cradle is DockSure. |
| Guideline |  |  | Omit articles and plurals from product names in headings. | Warning |  | The Meridian MX3 Pumps | Meridian MX3 Pump | Do not add articles or plurals to product names in headings. |
| Guideline |  |  | Limit each step to one action and, where relevant, its result. | Suggestion |  | Press Start and close the clamp. | Press Start. | 6.1 Limit each step to one action and, where relevant, its result. |
| Guideline |  |  | State the condition that makes a step necessary instead of writing “if necessary.” | Suggestion |  | If necessary, close the clamp. | Close the clamp if the infusion is complete. | 6.2 Avoid "if necessary"; state the condition that makes the step necessary. |
| Guideline |  |  | Avoid abbreviations that are not listed in the glossary. | Suggestion |  | Check the IV before starting. | Check the infusion set before starting. | 6.3 Avoid abbreviations not listed in the glossary. | 
```