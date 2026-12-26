```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Use British English. | Warning |  | The color of the centre’s sign is bright. | The colour of the centre’s sign is bright. | We write British English. |
| Pattern | `ize\b` | ise |  | Warning |  | We need to organize the event. | We need to organise the event. | Use -ise, not -ize (organise, recognise, apologise). |
| Word | color | colour |  | Warning |  | The color of the sign is bright. | The colour of the sign is bright. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Word | center | centre |  | Warning |  | The office is in the city center. | The office is in the city centre. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Guideline |  |  | Use programme for a course or event, but use program for software. | Warning |  | The training program starts tomorrow. | The training programme starts tomorrow. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Guideline |  |  | Use licence as a noun and license as a verb. | Warning |  | You need to license to drive. | You need a licence to drive. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Word | inquiry | enquiry |  | Warning |  | Send us your inquiry by email. | Send us your enquiry by email. | Write "enquiry", not "inquiry". |
| Guideline |  |  | Use cheque for payments, not check. | Error |  | Please send a check for payment. | Please send a cheque for payment. | Write "cheque", never "check", for payments. |
| Guideline |  |  | Write dates as day, month and four-digit year without a comma or ordinal suffix. | Warning |  | The event is on 5th March, 2026. | The event is on 5 March 2026. | Dates are written 5 March 2026: no comma and no "th". |
| Pattern | `\b\d{2}/\d{2}/\d{4}\b` |  |  | Error |  | The appointment is on 03/05/2026. | The appointment is on 5 March 2026. | Never write 03/05/2026. |
| Guideline |  |  | Write times with a full stop and lowercase am or pm attached without a space. | Warning |  | The meeting starts at 9:30 AM. | The meeting starts at 9.30am. | Times use a full stop and am or pm with no space, like 9.30am. |
| Pattern | `\b\d{1,2}:\d{2}\b` |  |  | Warning |  | The meeting starts at 09:30. | The meeting starts at 9.30am. | Don't write 09:30 or 9:30 AM. |
| Guideline |  |  | Use to between the endpoints of a range. | Warning |  | The office is open Monday-Friday. | The office is open Monday to Friday. | Ranges take "to": Monday to Friday, not Monday-Friday. |
| Pattern | `£\s` | £ |  | Warning |  | The fee is £ 25. | The fee is £25. | Money: use £ with no space (£25), and drop ".00" from whole pounds. |
| Guideline |  |  | Drop .00 from whole-pound amounts. | Warning |  | The fee is £25.00. | The fee is £25. | Money: use £ with no space (£25), and drop ".00" from whole pounds. |
| Guideline |  |  | Include a comma in numbers of 1,000 and over. | Warning |  | The council serves 2500 residents. | The council serves 2,500 residents. | Numbers of 1,000 and over take a comma. |
| Guideline |  |  | Spell out numbers from one to nine except in addresses, money and times. | Warning |  | We received 5 applications. | We received five applications. | Spell out one to nine, except in addresses, money and times. |
| Word | regarding | about |  | Warning |  | Contact us regarding your application. | Contact us about your application. | Say "about" rather than "regarding" or "with regard to". |
| Word | with regard to | about |  | Warning |  | Contact us with regard to your application. | Contact us about your application. | Say "about" rather than "regarding" or "with regard to". |
| Word | prior to | before |  | Warning |  | Apply prior to the deadline. | Apply before the deadline. | Say "before" rather than "prior to". |
| Word | assist | help |  | Warning |  | We can assist you with the form. | We can help you with the form. | Say "help" rather than "assist". |
| Word | purchase | buy |  | Warning |  | You can purchase a permit online. | You can buy a permit online. | Say "buy" rather than "purchase". |
| Word | whilst | while |  | Warning |  | You can apply whilst you are at home. | You can apply while you are at home. | Do not use "whilst" or "amongst": use "while" and "among". |
| Word | amongst | among |  | Warning |  | The scheme is popular amongst residents. | The scheme is popular among residents. | Do not use "whilst" or "amongst": use "while" and "among". |
| Word | please be advised | (delete) |  | Warning |  | Please be advised that the office is closed. | The office is closed. | Avoid "please be advised". |
| Pattern | `e\.g\.` | for example |  | Warning |  | You can provide proof, e.g. a bill. | You can provide proof, for example a bill. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Pattern | `i\.e\.` | that is |  | Warning |  | The service is online, i.e. you can apply on our website. | The service is online, that is, you can apply on our website. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Pattern | `etc\.` | and so on |  | Warning |  | Bring proof of address, such as a bill, bank statement, etc. | Bring proof of address, such as a bill, bank statement, and so on. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Guideline |  |  | Capitalize both words in Council Tax. | Warning |  | You can pay your Council tax online. | You can pay your Council Tax online. | "Council Tax" has capitals. |
| Term | Council tax, council tax | Council Tax |  | Warning |  | You can pay your Council tax online. | You can pay your Council Tax online. | "Council Tax" has capitals. |
| Guideline |  |  | Write the council in lowercase unless using its full name. | Warning |  | The Council is responsible for the service. | The council is responsible for the service. | "the council" does not, unless it is the full name, Harbourside Council. |
| Term | Harbourside council | Harbourside Council |  | Warning |  | Harbourside council provides the service. | Harbourside Council provides the service. | "the council" does not, unless it is the full name, Harbourside Council. |
| Term | My Harbourside, Myharbourside | MyHarbourside |  | Warning |  | Visit My Harbourside to use the portal. | Visit MyHarbourside to use the portal. | Our portal is MyHarbourside (one word). |
| Term | Green Bin Plus, Greenbin Plus | GreenBin Plus |  | Warning |  | Green Bin Plus is our recycling scheme. | GreenBin Plus is our recycling scheme. | The recycling scheme is GreenBin Plus. |
| Guideline |  |  | Address the reader as you and refer to the council as we. | Warning |  | Residents can contact the council if they need help. | You can contact us if you need help. | Write to the reader as "you" and call the council "we". |
| Guideline |  |  | Be direct and polite. | Warning |  | It may perhaps be possible for you to submit the form. | You can submit the form. | Be direct and polite. |
| Guideline |  |  | Do not use capital letters for emphasis. | Warning |  | Apply NOW to get a permit. | Apply now to get a permit. | Don't use capital letters for emphasis. |
```