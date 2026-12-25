```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Pattern | \b[A-Za-z]+ize\b |  |  | Warning |  | We organize the event. | We organise the event. | Use -ise, not -ize (organise, recognise, apologise). |
| Word | color | colour |  | Warning |  | The color is bright. | The colour is bright. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Word | center | centre |  | Warning |  | Meet me in the center. | Meet me in the centre. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Word | program | programme |  | Warning |  | The council runs a training program. | The council runs a training programme. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Guideline |  |  | Use program for software and programme for other meanings. | Warning |  | We installed the new programme on the computer. | We installed the new program on the computer. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Guideline |  |  | Use licence as a noun and license as a verb. | Warning |  | You need a license to drive. | You need a licence to drive. | Use "colour", "centre", "programme" (but "program" for software), "licence" for the noun and "license" for the verb. |
| Word | inquiry | enquiry |  | Warning |  | Send us an inquiry. | Send us an enquiry. | Write "enquiry", not "inquiry". |
| Guideline |  |  | Use cheque for a payment, and use check only in other senses. | Error |  | Please send a check for payment. | Please send a cheque for payment. | Write "cheque", never "check", for payments. |
| Guideline |  |  | Write dates with the day, month and year, without a comma or ordinal suffix. | Warning |  | The date is 5th March, 2026. | The date is 5 March 2026. | Dates are written 5 March 2026: no comma and no "th". |
| Pattern | \b\d{2}/\d{2}/\d{4}\b |  |  | Error |  | The date is 03/05/2026. | The date is 5 March 2026. | Never write 03/05/2026. |
| Pattern | \b\d{1,2}(st\|nd\|rd\|th)\b |  |  | Warning |  | The date is 5th March 2026. | The date is 5 March 2026. | Dates are written 5 March 2026: no comma and no "th". |
| Pattern | \b\d{1,2}:\d{2}(\s?(am\|pm\|AM\|PM))?\b |  |  | Error |  | The meeting is at 9:30 AM. | The meeting is at 9.30am. | Don't write 09:30 or 9:30 AM. |
| Guideline |  |  | Write times with a full stop and am or pm immediately after the time. | Warning |  | The meeting is at 9:30am. | The meeting is at 9.30am. | Times use a full stop and am or pm with no space, like 9.30am. |
| Guideline |  |  | Write ranges with to instead of a hyphen. | Warning |  | The office is open Monday-Friday. | The office is open Monday to Friday. | Ranges take "to": Monday to Friday, not Monday-Friday. |
| Pattern | £\s\d |  |  | Warning |  | The fee is £ 25. | The fee is £25. | Money: use £ with no space (£25), and drop ".00" from whole pounds. |
| Pattern | \.00\b |  |  | Warning |  | The fee is £25.00. | The fee is £25. | Money: use £ with no space (£25), and drop ".00" from whole pounds. |
| Guideline |  |  | Use a comma in numbers of 1,000 and over. | Warning |  | The population is 12000. | The population is 12,000. | Numbers of 1,000 and over take a comma. |
| Guideline |  |  | Spell out numbers from one to nine except in addresses, money and times. | Warning |  | There are 3 rooms available. | There are three rooms available. | Spell out one to nine, except in addresses, money and times. |
| Word | regarding | about |  | Warning |  | Contact us regarding your application. | Contact us about your application. | Say "about" rather than "regarding" or "with regard to". |
| Word | with regard to | about |  | Warning |  | Contact us with regard to your application. | Contact us about your application. | Say "about" rather than "regarding" or "with regard to". |
| Word | prior to | before |  | Warning |  | Apply prior to the deadline. | Apply before the deadline. | Say "before" rather than "prior to". |
| Word | assist | help |  | Warning |  | We can assist you. | We can help you. | Say "help" rather than "assist". |
| Word | purchase | buy |  | Warning |  | You can purchase a pass online. | You can buy a pass online. | Say "buy" rather than "purchase". |
| Word | whilst | while |  | Error |  | You can apply whilst living here. | You can apply while living here. | Do not use "whilst" or "amongst": use "while" and "among". |
| Word | amongst | among |  | Error |  | The service is available amongst residents. | The service is available among residents. | Do not use "whilst" or "amongst": use "while" and "among". |
| Word | please be advised | (delete) |  | Warning |  | Please be advised that the office is closed. | The office is closed. | Avoid "please be advised". |
| Pattern | \be\.g\. | for example |  | Warning |  | You can apply online, e.g. through the portal. | You can apply online, for example through the portal. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Pattern | \bi\.e\. | that is |  | Warning |  | The service is free, i.e. it has no charge. | The service is free, that is it has no charge. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Pattern | \betc\. | and so on |  | Warning |  | Bring a pen, paper, etc. | Bring a pen, paper, and so on. | Avoid Latin abbreviations such as e.g., i.e. and etc.; write "for example", "that is" and "and so on". |
| Term | council tax, Council tax | Council Tax |  | Warning |  | You can pay your council tax online. | You can pay your Council Tax online. | "Council Tax" has capitals. |
| Guideline |  |  | Write council in lowercase unless it is part of the full name Harbourside Council. | Warning |  | The Council will respond to your enquiry. | The council will respond to your enquiry. | "the council" does not, unless it is the full name, Harbourside Council. |
| Term | Harbourside council | Harbourside Council |  | Warning |  | Contact Harbourside council for help. | Contact Harbourside Council for help. | "the council" does not, unless it is the full name, Harbourside Council. |
| Term | My Harbourside | MyHarbourside |  | Warning |  | Visit My Harbourside to access the portal. | Visit MyHarbourside to access the portal. | Our portal is MyHarbourside (one word). |
| Term | Green Bin Plus | GreenBin Plus |  | Warning |  | Green Bin Plus is our recycling scheme. | GreenBin Plus is our recycling scheme. | The recycling scheme is GreenBin Plus. |
| Guideline |  |  | Address the reader as you and refer to the council as we. | Warning |  | Residents can contact the council if they need help. | You can contact us if you need help. | Write to the reader as "you" and call the council "we". |
| Guideline |  |  | Write directly and politely. | Warning |  |  |  | Be direct and polite. |
| Guideline |  |  | Do not use capital letters for emphasis. | Error |  | This service is FREE for residents. | This service is free for residents. | Don't use capital letters for emphasis. |
```