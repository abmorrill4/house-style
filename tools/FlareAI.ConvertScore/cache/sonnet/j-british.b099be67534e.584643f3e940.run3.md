```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Guideline | | | Write in British English. | Warning | | Choose your favorite neighborhood. | Choose your favourite neighbourhood. | We write British English. |
| Word | organize | organise | | Warning | | We organize the collection. | We organise the collection. | Use -ise, not -ize (organise, recognise, apologise). |
| Word | recognize | recognise | | Warning | | We recognize your account. | We recognise your account. | Use -ise, not -ize (organise, recognise, apologise). |
| Word | apologize | apologise | | Warning | | We apologize for the delay. | We apologise for the delay. | Use -ise, not -ize (organise, recognise, apologise). |
| Word | color | colour | | Warning | | Choose the color of your bin. | Choose the colour of your bin. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Word | center | centre | | Warning | | Visit the leisure center. | Visit the leisure centre. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Guideline | | | Use programme, except write program for software. | Warning | | The council runs a recycling program. | The council runs a recycling programme. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Guideline | | | Use licence for the noun and license for the verb. | Warning | | You need a license to hold an event. | You need a licence to hold an event. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Word | inquiry | enquiry | | Warning | | Send us an inquiry online. | Send us an enquiry online. | Write "enquiry", not "inquiry". |
| Guideline | | | Write cheque, not check, when referring to payments. | Error | | You can pay by check. | You can pay by cheque. | Write "cheque", never "check", for payments. |
| Pattern | \b\d{1,2}(?:st\|nd\|rd\|th)\s+(?:January\|February\|March\|April\|May\|June\|July\|August\|September\|October\|November\|December)\b | Write the date without th, st, nd or rd, such as 5 March 2026 | | Warning | | The meeting is on 5th March 2026. | The meeting is on 5 March 2026. | Dates are written 5 March 2026: no comma and no "th". |
| Pattern | \b(?:January\|February\|March\|April\|May\|June\|July\|August\|September\|October\|November\|December)(?:\s+\d{1,2})?,\s+\d{4}\b | Write the date without a comma, such as 5 March 2026 | | Warning | | The deadline is 5 March, 2026. | The deadline is 5 March 2026. | Dates are written 5 March 2026: no comma and no "th". |
| Pattern | \b\d{1,2}/\d{1,2}/\d{4}\b | Write the date in words, such as 5 March 2026 | | Error | | Your visit is on 03/05/2026. | Your visit is on 5 March 2026. | Never write 03/05/2026. |
| Pattern | \b\d{1,2}:\d{2}\b | Write the time with a full stop, such as 9.30am | | Warning | | The office opens at 09:30. | The office opens at 9.30am. | Don't write 09:30 or 9:30 AM. |
| Pattern | \b\d{1,2}(?:\.\d{2})?\s+(?:am\|pm)\b | Write am or pm with no space, such as 9.30am | | Warning | | The office opens at 9.30 am. | The office opens at 9.30am. | Times use a full stop and am or pm with no space, like 9.30am. |
| Pattern | \b(?:Monday\|Tuesday\|Wednesday\|Thursday\|Friday\|Saturday\|Sunday)\s*[-–]\s*(?:Monday\|Tuesday\|Wednesday\|Thursday\|Friday\|Saturday\|Sunday)\b | to | | Warning | | We are open Monday-Friday. | We are open Monday to Friday. | Ranges take "to": Monday to Friday, not Monday-Friday. |
| Pattern | \b\d{1,2}(?:\.\d{2})?(?:am\|pm)\s*[-–]\s*\d{1,2}(?:\.\d{2})?(?:am\|pm)\b | to | | Warning | | We are open 9am-5pm. | We are open 9am to 5pm. | Ranges take "to": Monday to Friday, not Monday-Friday. |
| Pattern | £\s+\d | Write £ with no space, such as £25 | | Warning | | The fee is £ 25. | The fee is £25. | Money: use £ with no space (£25), and drop ".00" from whole pounds. |
| Pattern | £\d[\d,]*\.00\b | Drop .00 from whole pounds, such as £25 | | Warning | | The fee is £25.00. | The fee is £25. | Money: use £ with no space (£25), and drop ".00" from whole pounds. |
| Guideline | | | Put a comma in numbers of 1,000 and over. | Warning | | The scheme has helped 12000 residents. | The scheme has helped 12,000 residents. | Numbers of 1,000 and over take a comma. |
| Guideline | | | Spell out numbers one to nine, except in addresses, money and times. | Warning | | You can bring 3 bags. | You can bring three bags. | Spell out one to nine, except in addresses, money and times. |
| Word | regarding | about | | Warning | | We are writing regarding your bin. | We are writing about your bin. | Say "about" rather than "regarding" or "with regard to". |
| Word | with regard to | about | | Warning | | We are writing with regard to your bin. | We are writing about your bin. | Say "about" rather than "regarding" or "with regard to". |
| Word | prior to | before | | Warning | | Apply prior to the deadline. | Apply before the deadline. | Say "before" rather than "prior to". |
| Word | assist | help | | Warning | | We can assist you with your form. | We can help you with your form. | Say "help" rather than "assist". |
| Word | purchase | buy | | Warning | | You can purchase a permit online. | You can buy a permit online. | Say "buy" rather than "purchase". |
| Word | whilst | while | | Warning | | Please wait whilst we check your details. | Please wait while we check your details. | Do not use "whilst" or "amongst": use "while" and "among". |
| Word | amongst | among | | Warning | | Share the leaflet amongst your neighbours. | Share the leaflet among your neighbours. | Do not use "whilst" or "amongst": use "while" and "among". |
| Word | please be advised | (delete) | | Warning | | Please be advised that the office is closed. | The office is closed. | Avoid "please be advised". |
| Pattern | \be\.g\. | for example | | Warning | | Bring ID, e.g. a passport. | Bring ID, for example a passport. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Pattern | \bi\.e\. | that is | | Warning | | Pay by Friday, i.e. the deadline. | Pay by Friday, that is the deadline. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Pattern | \betc\. | and so on | | Warning | | Bring forms, photos etc. with you. | Bring forms, photos and so on with you. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Term | council tax, Council tax | Council Tax | | Warning | | You can pay your council tax online. | You can pay your Council Tax online. | "Council Tax" has capitals. |
| Guideline | | | Write the council in lowercase unless it is the full name, Harbourside Council. | Warning | | Contact the Council about your bin. | Contact the council about your bin. | "the council" does not, unless it is the full name, Harbourside Council. |
| Term | My Harbourside, Myharbourside, myharbourside | MyHarbourside | | Warning | | Sign in to My Harbourside. | Sign in to MyHarbourside. | Our portal is MyHarbourside (one word). |
| Term | Greenbin Plus, Green Bin Plus, GreenBin plus | GreenBin Plus | | Warning | | Join the Green Bin Plus scheme. | Join the GreenBin Plus scheme. | The recycling scheme is GreenBin Plus. |
| Guideline | | | Address the reader as you. | Warning | | Residents can pay online. | You can pay online. | Write to the reader as "you" and call the council "we". |
| Guideline | | | Refer to the council as we. | Warning | | The council will reply within 10 days. | We will reply within 10 days. | Write to the reader as "you" and call the council "we". |
| Guideline | | | Be direct and polite. | Warning | | Send the form now or we can't help you. | Please send us the form so that we can help you. | Be direct and polite. |
| Guideline | | | Avoid capital letters for emphasis. | Warning | | You MUST pay by Friday. | You must pay by Friday. | Don't use capital letters for emphasis. |
```