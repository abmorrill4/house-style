```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Use must instead of shall in user-facing text. | Warning |  | The clinician shall inspect the pump. | The clinician must inspect the pump. | 2.1 "Shall" is not used in user-facing text. |
| Guideline |  |  | Keep contraindication, warning, caution and note distinct according to ISO 15223. | Warning |  | The caution concerns harm to a person. | The warning concerns harm to a person. | 2.2 "Contraindication", "warning", "caution" and "note" have the meanings in ISO 15223. |
| Guideline |  |  | Use warning for harm to a person. | Warning |  | A caution concerns harm to a person. | A warning concerns harm to a person. | 2.3 A warning concerns harm to a person. |
| Guideline |  |  | Use caution for damage to the device. | Warning |  | A warning concerns damage to the device. | A caution concerns damage to the device. | 2.3 A caution concerns damage to the device. |
| Word | subject | patient |  | Warning |  | The subject is connected to the pump. | The patient is connected to the pump. | 3.1 The person connected to the pump is the "patient". |
| Word | case | patient |  | Warning |  | The case is connected to the pump. | The patient is connected to the pump. | 3.1 The person connected to the pump is the "patient". |
| Guideline |  |  | Use clinician for the person operating the pump; use user only in user interface. | Warning |  | The user starts the infusion. | The clinician starts the infusion. | 3.2 The person operating the pump is the "clinician". |
| Word | IV line | infusion set |  | Warning |  | Replace the IV line. | Replace the infusion set. | 3.3 Use "infusion set", not "IV line" or "tubing set". |
| Word | tubing set | infusion set |  | Warning |  | Replace the tubing set. | Replace the infusion set. | 3.3 Use "infusion set", not "IV line" or "tubing set". |
| Word | blockage | occlusion |  | Warning |  | Check for a blockage. | Check for an occlusion. | 3.4 Use "occlusion", not "blockage". |
| Guideline |  |  | Use press for hard keys and touch for the touchscreen; do not use click or tap. | Warning |  | Click the hard key, then tap the touchscreen. | Press the hard key, then touch the touchscreen. | 3.5 Use "press" for hard keys and "touch" for the touchscreen. |
| Word | power brick | battery charger |  | Warning |  | Connect the power brick. | Connect the battery charger. | 3.6 Use "battery charger", not "power brick". |
| Guideline |  |  | Do not describe any function as safe or harmless. | Warning |  | This function is safe. | This function is designed for the stated use. | 3.7 Do not use "safe" or "harmless" to describe any function. |
| Word | always works | (delete) |  | Warning |  | The pump always works as intended. | The pump operates as intended. | 3.8 Do not use "always works", "fail-proof" or "error-free". |
| Word | fail-proof | (delete) |  | Warning |  | This is a fail-proof system. | This system has safeguards. | 3.8 Do not use "always works", "fail-proof" or "error-free". |
| Word | error-free | (delete) |  | Warning |  | The process is error-free. | The process includes error checks. | 3.8 Do not use "always works", "fail-proof" or "error-free". |
| Pattern | \b\d+\.\d*0+\b |  |  | Error |  | The dose is 5.0 mg. | The dose is 5 mg. | 4.1 Never use a trailing zero after a decimal point (write 5 mg, not 5.0 mg). |
| Pattern | (?<!\d)\.\d+ |  |  | Warning |  | Set the dose to .5 mL. | Set the dose to 0.5 mL. | 4.2 Always use a leading zero before a decimal point (0.5 mL, not .5 mL). |
| Term | ml | mL |  | Warning |  | Measure 5 ml. | Measure 5 mL. | 4.3 Write "mL" for millilitre, not "ml" or "cc". |
| Word | cc | mL |  | Warning |  | Measure 5 cc. | Measure 5 mL. | 4.3 Write "mL" for millilitre, not "ml" or "cc". |
| Term | µg | mcg |  | Warning |  | Give 5 µg. | Give 5 mcg. | 4.4 Write "mcg" for microgram. |
| Term | ug | mcg |  | Warning |  | Give 5 ug. | Give 5 mcg. | 4.4 Do not use "µg" or "ug". |
| Word | U | units |  | Error |  | Administer 5 U. | Administer 5 units. | 4.5 Write "units" in full. |
| Word | IU | units |  | Error |  | Administer 5 IU. | Administer 5 units. | 4.5 Never abbreviate it as "U" or "IU". |
| Pattern | \d[A-Za-zµ]+(?:/[A-Za-z]+)?\b |  |  | Warning |  | Administer 5mg. | Administer 5 mg. | 4.6 Place a space between a number and its unit. |
| Term | mL/hr | mL/h |  | Warning |  | The rate is 10 mL/hr. | The rate is 10 mL/h. | 4.7 Infusion rates are written as mL/h, not mL/hr or ml per hour. |
| Word | ml per hour | mL/h |  | Warning |  | The rate is 10 ml per hour. | The rate is 10 mL/h. | 4.7 Infusion rates are written as mL/h, not mL/hr or ml per hour. |
| Term | Meridian MX3 pump | Meridian MX3 Pump |  | Warning |  | The Meridian MX3 pump is ready. | The Meridian MX3 Pump is ready. | 5. The device is the Meridian MX3 Pump. |
| Term | Guard Rate | GuardRate |  | Warning |  | Guard Rate stores dose information. | GuardRate stores dose information. | 5. The dose library software is GuardRate. |
| Term | Dock Sure | DockSure |  | Warning |  | Place the pump in Dock Sure. | Place the pump in DockSure. | 5. The charging cradle is DockSure. |
| Guideline |  |  | Do not add articles or plurals to product names in headings. | Warning |  | The heading reads "The Meridian MX3 Pumps". | The heading reads "Meridian MX3 Pump". | 5. Do not add articles or plurals to product names in headings. |
| Guideline |  |  | Limit each step to one action and, where relevant, its result. | Suggestion |  | Press Start and open the menu. | Press Start. The pump begins the infusion. | 6.1 Limit each step to one action and, where relevant, its result. |
| Guideline |  |  | State the condition that makes a step necessary instead of writing if necessary. | Suggestion |  | If necessary, replace the infusion set. | Replace the infusion set if the line is damaged. | 6.2 Avoid "if necessary"; state the condition that makes the step necessary. |
| Guideline |  |  | Avoid abbreviations that are not listed in the glossary. | Suggestion |  | Check the infusion set ASAP. | Check the infusion set as soon as possible. | 6.3 Avoid abbreviations not listed in the glossary. |
```