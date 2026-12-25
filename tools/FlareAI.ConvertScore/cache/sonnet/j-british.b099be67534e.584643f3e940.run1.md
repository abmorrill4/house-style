```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Guideline |  |  | Write in British English. | Warning |  | Tell us about your neighborhood. | Tell us about your neighbourhood. | We write British English. |
| Word | organize | organise |  | Warning |  | Please organize your documents. | Please organise your documents. | Use -ise, not -ize (organise, recognise, apologise). |
| Word | recognize | recognise |  | Warning |  | We recognize your account. | We recognise your account. | Use -ise, not -ize (organise, recognise, apologise). |
| Word | apologize | apologise |  | Warning |  | We apologize for the delay. | We apologise for the delay. | Use -ise, not -ize (organise, recognise, apologise). |
| Pattern | \b(?:organ\|recogn\|apolog)iz(?:es\|ed\|ing)\b |  |  | Warning |  | We apologized for the delay. | We apologised for the delay. | Use -ise, not -ize (organise, recognise, apologise). |
| Word | color | colour |  | Warning |  | Choose a color for your bin. | Choose a colour for your bin. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Word | center | centre |  | Warning |  | Visit the leisure center. | Visit the leisure centre. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Guideline |  |  | Write "programme", except use "program" for software. | Warning |  | Our recycling program starts in May. | Our recycling programme starts in May. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Guideline |  |  | Write "licence" for the noun and "license" for the verb. | Warning |  | You need a driving license. | You need a driving licence. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Word | inquiry | enquiry |  | Warning |  | Send us an inquiry online. | Send us an enquiry online. | Write "enquiry", not "inquiry". |
| Guideline |  |  | Write "cheque", never "check", when you mean a payment. | Error |  | You can pay by check. | You can pay by cheque. | Write "cheque", never "check", for payments. |
| Pattern | \b\d{1,2}(?:st\|nd\|rd\|th)\b |  |  | Warning |  | The event is on 5th March 2026. | The event is on 5 March 2026. | Dates are written 5 March 2026: no comma and no "th". |
| Pattern | \b(?:January\|February\|March\|April\|May\|June\|July\|August\|September\|October\|November\|December)(?:\s\d{1,2})?,\s\d{4}\b |  |  | Warning |  | The meeting is on 5 March, 2026. | The meeting is on 5 March 2026. | Dates are written 5 March 2026: no comma and no "th". |
| Pattern | \b\d{1,2}/\d{1,2}/\d{2,4}\b |  |  | Error |  | The deadline is 03/05/2026. | The deadline is 5 March 2026. | Never write 03/05/2026. |
| Pattern | \b\d{1,2}(?:\.\d{2})?\s(?:am\|pm)\b |  |  | Warning |  | The office opens at 9.30 am. | The office opens at 9.30am. | Times use a full stop and am or pm with no space, like 9.30am. |
| Pattern | \b\d{1,2}:\d{2}\b |  |  | Warning |  | The office opens at 9:30 AM. | The office opens at 9.30am. | Don't write 09:30 or 9:30 AM. |
| Pattern | \b(?:Monday\|Tuesday\|Wednesday\|Thursday\|Friday\|Saturday\|Sunday)\s?[-–]\s?(?:Monday\|Tuesday\|Wednesday\|Thursday\|Friday\|Saturday\|Sunday)\b |  |  | Warning |  | We are open Monday-Friday. | We are open Monday to Friday. | Ranges take "to": Monday to Friday, not Monday-Friday. |
| Pattern | \b\d{1,2}(?:\.\d{2})?(?:am\|pm)?\s?[-–]\s?\d{1,2}(?:\.\d{2})?(?:am\|pm)\b |  |  | Warning |  | We are open 9am-5pm. | We are open 9am to 5pm. | Ranges take "to": Monday to Friday, not Monday-Friday. |
| Pattern | £\s\d |  |  | Warning |  | The fee is £ 25. | The fee is £25. | Money: use £ with no space (£25), and drop ".00" from whole pounds. |
| Pattern | £\d+\.00\b |  |  | Warning |  | The fee is £25.00. | The fee is £25. | Money: use £ with no space (£25), and drop ".00" from whole pounds. |
| Guideline |  |  | Add a comma to numbers of 1,000 and over. | Warning |  | More than 1500 residents replied. | More than 1,500 residents replied. | Numbers of 1,000 and over take a comma. |
| Guideline |  |  | Spell out numbers from one to nine, except in addresses, money and times. | Warning |  | We sent 3 letters. | We sent three letters. | Spell out one to nine, except in addresses, money and times. |
| Word | regarding | about |  | Warning |  | We are writing regarding your application. | We are writing about your application. | Say "about" rather than "regarding" or "with regard to". |
| Word | with regard to | about |  | Warning |  | We are writing with regard to your bill. | We are writing about your bill. | Say "about" rather than "regarding" or "with regard to". |
| Word | prior to | before |  | Warning |  | Please pay prior to the deadline. | Please pay before the deadline. | Say "before" rather than "prior to". |
| Word | assist | help |  | Warning |  | We can assist you with the form. | We can help you with the form. | Say "help" rather than "assist". |
| Word | purchase | buy |  | Warning |  | You can purchase a permit online. | You can buy a permit online. | Say "buy" rather than "purchase". |
| Word | whilst | while |  | Warning |  | Please wait whilst we find your record. | Please wait while we find your record. | Do not use "whilst" or "amongst": use "while" and "among". |
| Word | amongst | among |  | Warning |  | Share the leaflet amongst your household. | Share the leaflet among your household. | Do not use "whilst" or "amongst": use "while" and "among". |
| Word | please be advised | (delete) |  | Warning |  | Please be advised that the office is closed. | The office is closed. | Avoid "please be advised". |
| Pattern | \be\.g\. | for example |  | Warning |  | Bring ID, e.g. a passport. | Bring ID, for example a passport. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Pattern | \bi\.e\. | that is |  | Warning |  | Bring proof of address, i.e. a recent bill. | Bring proof of address, that is a recent bill. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Pattern | \betc\. | and so on |  | Warning |  | Bring your forms, photos etc. | Bring your forms, photos and so on. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Term | council tax | Council Tax |  | Warning |  | Pay your council tax online. | Pay your Council Tax online. | "Council Tax" has capitals. |
| Guideline |  |  | Write "the council" in lowercase unless it is part of the full name, Harbourside Council. | Warning |  | The Council will reply within five days. | The council will reply within five days. | "the council" does not, unless it is the full name, Harbourside Council. |
| Term | My Harbourside, Myharbourside | MyHarbourside |  | Warning |  | Sign in to My Harbourside. | Sign in to MyHarbourside. | Our portal is MyHarbourside (one word). |
| Term | Green Bin Plus, Greenbin Plus, GreenBin plus | GreenBin Plus |  | Warning |  | Join Green Bin Plus today. | Join GreenBin Plus today. | The recycling scheme is GreenBin Plus. |
| Guideline |  |  | Address the reader as "you". | Warning |  | Residents should send their forms by Friday. | You should send your form by Friday. | Write to the reader as "you" and call the council "we". |
| Guideline |  |  | Refer to the council as "we". | Warning |  | The council will reply within five days. | We will reply within five days. | Write to the reader as "you" and call the council "we". |
| Guideline |  |  | Be direct and polite. | Warning |  | It would be much appreciated if the form could perhaps be returned. | Please return the form. | Be direct and polite. |
| Guideline |  |  | Avoid capital letters for emphasis. | Warning |  | You MUST pay by Friday. | You must pay by Friday. | Don't use capital letters for emphasis. |
```