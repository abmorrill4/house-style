```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Guideline |  |  | Call the businesses that pay for Tidewell customers. | Warning |  | Clients pay a monthly fee for their Tidewell plan. | Customers pay a monthly fee for their Tidewell plan. | "Customers" are the businesses that pay us. |
| Guideline |  |  | Call the people who book appointments with customers clients. | Warning |  | Your customers can book appointments online. | Your clients can book appointments online. | The people who book appointments with them are "clients". |
| Word | user, users |  |  | Error |  | Your users can book appointments online. | Your clients can book appointments online. | Never call either of them "users" in help articles. |
| Guideline |  |  | Use appointment instead of booking, except in the product name Instant Booking. | Warning |  | Clients can manage their booking online. | Clients can manage their appointment online. | We stopped saying "booking" last year, except in the product name Instant Booking, which keeps both capitals. |
| Term | TideWell | Tidewell |  | Warning |  | Log in to TideWell to see your calendar. | Log in to Tidewell to see your calendar. | Tidewell (not TideWell), SmartCal (one word), Instant Booking, and Tidewell Pay. |
| Term | Smart Cal, Smartcal | SmartCal |  | Warning |  | Open Smart Cal to see your schedule. | Open SmartCal to see your schedule. | Tidewell (not TideWell), SmartCal (one word), Instant Booking, and Tidewell Pay. |
| Term | Instant booking, instant booking | Instant Booking |  | Warning |  | Turn on Instant booking for your page. | Turn on Instant Booking for your page. | We stopped saying "booking" last year, except in the product name Instant Booking, which keeps both capitals. |
| Term | Tidewell pay | Tidewell Pay |  | Warning |  | Set up Tidewell pay for your business. | Set up Tidewell Pay for your business. | Tidewell (not TideWell), SmartCal (one word), Instant Booking, and Tidewell Pay. |
| Term | stripe | Stripe |  | Warning |  | Tidewell Pay connects to stripe. | Tidewell Pay connects to Stripe. | The payment processor is Stripe. |
| Word | simply | (delete) |  | Warning |  | Simply select Save. | Select Save. | Drop "simply". |
| Word | click | select |  | Warning | Half our customers are on phones. | Click Save to finish. | Select Save to finish. | And we say "select", not "click", because half our customers are on phones. |
| Guideline |  |  | Use "set up", two words, when it is a verb. | Warning |  | Setup your calendar before you invite clients. | Set up your calendar before you invite clients. | "Set up" is the verb ("set up your calendar"). |
| Guideline |  |  | Use "setup", one word, when it is a noun. | Warning |  | Finish set up before you invite clients. | Finish setup before you invite clients. | "Setup" is the noun ("finish setup"). |
| Pattern | \b\d{1,2}(?::\d{2})?[AaPp][Mm]\b |  |  | Warning |  | Your appointment is at 3:00pm. | Your appointment is at 3:00 PM. | Don't write 3pm, 3:00pm or 15:00. |
| Pattern | (?-i:\b\d{1,2}(?::\d{2})?\s[ap]m\b) |  |  | Warning |  | Your appointment is at 3:00 pm. | Your appointment is at 3:00 PM. | Write times like 3:00 PM, with a space and capital PM. |
| Pattern | \b(?:1[3-9]\|2[0-3]):[0-5]\d\b |  |  | Warning |  | The class starts at 15:00. | The class starts at 3:00 PM. | Don't write 3pm, 3:00pm or 15:00. |
| Pattern | \b\d{1,2}/\d{1,2}(?:/\d{2,4})?\b |  |  | Error |  | Your appointment is on 6/4. | Your appointment is on June 4. | Spell out the month in dates (June 4), never 6/4. |
| Guideline |  |  | Start headings with a verb when the article is a task. | Warning |  | New staff members | Add a staff member | Start them with a verb when the article is a task ("Add a staff member"). |
| Guideline |  |  | Use sentence case in headings. | Warning |  | Add A Staff Member | Add a staff member | Use sentence case. |
| Guideline |  |  | Avoid question marks in headings. | Warning |  | How do I add a staff member? | Add a staff member | No question marks in headings. |
| Guideline |  |  | Use contractions such as "don't" instead of "do not". | Warning | Contractions read friendlier. | Do not forget to save your changes. | Don't forget to save your changes. | "Don't" reads friendlier than "do not". |
| Guideline |  |  | Write "do not" in full in warnings about losing data. | Warning |  | Don't delete this folder, or you will lose your data. | Do not delete this folder, or you will lose your data. | The exception is warnings about losing data, where you write "do not" in full. |
| Word | guarantee |  |  | Warning | Legal won't let us use them. | We guarantee that your data is safe. | We protect your data. | Don't write either one anywhere. |
| Word | HIPAA compliant |  |  | Warning | Legal won't let us use them. | Tidewell is HIPAA compliant. | Tidewell protects your clients' data. | Don't write either one anywhere. |
| Guideline |  |  | Avoid "unlimited" unless the plan really has no limit. | Warning |  | The Basic plan includes unlimited appointments. | The Basic plan includes 500 appointments a month. | Also avoid "unlimited" unless the plan really has no limit. |
| Word | the hamburger | the menu icon |  | Warning |  | Select the hamburger to open the menu. | Select the menu icon to open the menu. | Say "the menu icon", not "the hamburger" or "the kebab". |
| Word | the kebab | the menu icon |  | Warning |  | Select the kebab to see more options. | Select the menu icon to see more options. | Say "the menu icon", not "the hamburger" or "the kebab". |
| Word | the cog | the settings icon |  | Warning |  | Select the cog to open your account options. | Select the settings icon to open your account options. | Say "the settings icon", not "the cog" or "the gear". |
| Word | the gear | the settings icon |  | Warning |  | Select the gear to open your account options. | Select the settings icon to open your account options. | Say "the settings icon", not "the cog" or "the gear". |
| Guideline |  |  | Use numerals for all numbers, including one to nine, unless the sentence starts with the number. | Warning |  | Add three staff members. | Add 3 staff members. | Numerals for everything, including one to nine, except when a sentence starts with a number. |
| Guideline |  |  | Apologize only once in an outage message. | Warning |  | We're sorry for the outage. We apologize again for the trouble. | We're sorry for the outage. | Apologize once, say what happened, say what we're doing. |
| Guideline |  |  | Say what happened in an outage message. | Warning |  | We're sorry for the outage. | We're sorry. A database failure took the calendar offline. | Apologize once, say what happened, say what we're doing. |
| Guideline |  |  | Say what we're doing about the outage. | Warning |  | We're sorry. A database failure took the calendar offline. | We're sorry. A database failure took the calendar offline, and our engineers are restoring it now. | Apologize once, say what happened, say what we're doing. |
| Guideline |  |  | Avoid promising a date unless engineering gave you one. | Warning |  | We will restore service by Friday. | We are working to restore service. | Don't promise a date unless engineering gave you one. |
```