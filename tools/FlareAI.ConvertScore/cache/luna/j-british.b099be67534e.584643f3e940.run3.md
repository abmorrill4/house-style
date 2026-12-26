```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Use British English spelling. | Warning |  | The color is bright. | The colour is bright. | We write British English. |
| Guideline |  |  | Use -ise rather than -ize in words. | Warning |  | Please organize the event. | Please organise the event. | Use -ise, not -ize (organise, recognise, apologise). |
| Word | organize | organise |  | Warning |  | We will organize the event. | We will organise the event. | Use -ise, not -ize (organise, recognise, apologise). |
| Word | recognize | recognise |  | Warning |  | I recognize the name. | I recognise the name. | Use -ise, not -ize (organise, recognise, apologise). |
| Word | apologize | apologise |  | Warning |  | We apologize for the delay. | We apologise for the delay. | Use -ise, not -ize (organise, recognise, apologise). |
| Word | color | colour |  | Warning |  | Choose a color for the sign. | Choose a colour for the sign. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Word | center | centre |  | Warning |  | The centre is open. | The centre is open. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Guideline |  |  | Use programme except when referring to software, for which you should use program. | Warning |  | The event program starts at noon. | The event programme starts at noon. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Guideline |  |  | Use licence for the noun and license for the verb. | Warning |  | You need a license to drive. | You need a licence to drive. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Word | inquiry | enquiry |  | Warning |  | Send us an inquiry. | Send us an enquiry. | Write "enquiry", not "inquiry". |
| Guideline |  |  | Use cheque, not check, when referring to a payment. | Warning |  | Pay by check. | Pay by cheque. | Write "cheque", never "check", for payments. |
| Guideline |  |  | Write dates as day, month and year, without commas or ordinal suffixes. | Warning |  | The date is March 5, 2026. | The date is 5 March 2026. | Dates are written 5 March 2026: no comma and no "th". |
| Pattern | \b\d{2}/\d{2}/\d{4}\b |  |  | Error |  | The date is 03/05/2026. | The date is 5 March 2026. | Never write 03/05/2026. |
| Pattern | \b\d{1,2}(st\|nd\|rd\|th)\s+[A-Z][a-z]+\s+\d{4}\b |  |  | Error |  | The date is 5th March 2026. | The date is 5 March 2026. | Dates are written 5 March 2026: no comma and no "th". |
| Pattern | \b[A-Z][a-z]+\s+\d{1,2},\s+\d{4}\b |  |  | Error |  | The date is March 5, 2026. | The date is 5 March 2026. | Dates are written 5 March 2026: no comma and no "th". |
| Guideline |  |  | Write times with a full stop and lowercase am or pm, with no space. | Warning |  | The meeting is at 9:30 AM. | The meeting is at 9.30am. | Times use a full stop and am or pm with no space, like 9.30am. |
| Pattern | \b\d{1,2}:\d{2}\b |  |  | Error |  | The meeting is at 09:30. | The meeting is at 9.30am. | Don't write 09:30 or 9:30 AM. |
| Pattern | \b\d{1,2}:\d{2}\s?(AM\|PM)\b |  |  | Error |  | The meeting is at 9:30 AM. | The meeting is at 9.30am. | Don't write 09:30 or 9:30 AM. |
| Guideline |  |  | Use to between the endpoints of a range. | Warning |  | The office is open Monday-Friday. | The office is open Monday to Friday. | Ranges take "to": Monday to Friday, not Monday-Friday. |
| Guideline |  |  | Use £ for money, with no space before the amount. | Warning |  | The fee is £ 25. | The fee is £25. | Money: use £ with no space (£25), and drop ".00" from whole pounds. |
| Pattern | £\s+\d+ |  |  | Error |  | The fee is £ 25. | The fee is £25. | Money: use £ with no space (£25), and drop ".00" from whole pounds. |
| Pattern | £\d+\.00\b |  |  | Warning |  | The fee is £25.00. | The fee is £25. | Money: use £ with no space (£25), and drop ".00" from whole pounds. |
| Guideline |  |  | Use a comma in numbers of 1,000 and over. | Warning |  | The town has 2500 residents. | The town has 2,500 residents. | Numbers of 1,000 and over take a comma. |
| Guideline |  |  | Spell out numbers from one to nine, except in addresses, money and times. | Warning |  | We received 4 applications. | We received four applications. | Spell out one to nine, except in addresses, money and times. |
| Word | regarding | about |  | Warning |  | This page is regarding your application. | This page is about your application. | Say "about" rather than "regarding" or "with regard to". |
| Word | with regard to | about |  | Warning |  | This page is with regard to your application. | This page is about your application. | Say "about" rather than "regarding" or "with regard to". |
| Word | prior to | before |  | Warning |  | Apply prior to the deadline. | Apply before the deadline. | Say "before" rather than "prior to". |
| Word | assist | help |  | Warning |  | We can assist you. | We can help you. | Say "help" rather than "assist". |
| Word | purchase | buy |  | Warning |  | You can purchase a permit online. | You can buy a permit online. | Say "buy" rather than "purchase". |
| Word | whilst | while |  | Error |  | You can apply whilst online. | You can apply while online. | Do not use "whilst" or "amongst": use "while" and "among". |
| Word | amongst | among |  | Error |  | The service is available amongst other options. | The service is available among other options. | Do not use "whilst" or "amongst": use "while" and "among". |
| Word | please be advised | (delete) |  | Warning |  | Please be advised that the office is closed. | The office is closed. | Avoid "please be advised". |
| Pattern | \be\.g\. | for example |  | Warning |  | Bring identification, e.g. a passport. | Bring identification, for example a passport. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Pattern | \bi\.e\. | that is |  | Warning |  | The office is closed, i.e. no staff are available. | The office is closed, that is, no staff are available. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Pattern | \betc\. | and so on |  | Warning |  | Bring forms, proof of address, etc. | Bring forms, proof of address, and so on. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Term | Council tax, council tax | Council Tax |  | Warning |  | I have a question about council tax. | I have a question about Council Tax. | "Council Tax" has capitals. |
| Guideline |  |  | Capitalize both words in Council Tax. | Warning |  | I have a question about Council tax. | I have a question about Council Tax. | "Council Tax" has capitals. |
| Guideline |  |  | Write the council in lowercase unless using its full name. | Warning |  | The Council will contact you. | The council will contact you. | "the council" does not, unless it is the full name, Harbourside Council. |
| Term | Harbourside council | Harbourside Council |  | Warning |  | Contact Harbourside council for help. | Contact Harbourside Council for help. | "the council" does not, unless it is the full name, Harbourside Council. |
| Term | My Harbourside, Myharbourside, myharbourside | MyHarbourside |  | Warning |  | Visit My Harbourside for more information. | Visit MyHarbourside for more information. | Our portal is MyHarbourside (one word). |
| Term | Greenbin Plus, Green Bin Plus, greenbin plus | GreenBin Plus |  | Warning |  | Green Bin Plus collects recycling. | GreenBin Plus collects recycling. | The recycling scheme is GreenBin Plus. |
| Guideline |  |  | Address the reader as you and refer to the council as we. | Warning |  | Residents can contact the council. | You can contact us. | Write to the reader as "you" and call the council "we". |
| Guideline |  |  | Write directly and politely. | Warning |  |  |  | Be direct and polite. |
| Guideline |  |  | Do not use capital letters for emphasis. | Error |  | This service is FREE. | This service is free. | Don't use capital letters for emphasis. |
```