```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Call the businesses that pay Tidewell customers. | Warning |  | We have many clients who pay us. | We have many customers who pay us. | "Customers" are the businesses that pay us. |
| Guideline |  |  | Call the people who book appointments with businesses clients. | Warning |  | Our customers can book appointments with the salon. | Our clients can book appointments with the salon. | The people who book appointments with them are "clients". |
| Guideline |  |  | Never call businesses or the people who book with them users in help articles. | Error |  | Users can book an appointment with a business. | Clients can book an appointment with a business. | Never call either of them "users" in help articles. |
| Guideline |  |  | Use appointment instead of booking, except in the product name Instant Booking. | Warning |  | A client made a booking. | A client made an appointment. | Appointment. We stopped saying "booking" last year, except in the product name Instant Booking, which keeps both capitals. |
| Term | TideWell | Tidewell |  | Warning |  | TideWell helps you manage appointments. | Tidewell helps you manage appointments. | Tidewell (not TideWell), SmartCal (one word), Instant Booking, and Tidewell Pay. |
| Term | Smart Cal | SmartCal |  | Warning |  | Open Smart Cal to manage your schedule. | Open SmartCal to manage your schedule. | Tidewell (not TideWell), SmartCal (one word), Instant Booking, and Tidewell Pay. |
| Term | Instant booking | Instant Booking |  | Warning |  | Open Instant booking to manage appointments. | Open Instant Booking to manage appointments. | Appointment. We stopped saying "booking" last year, except in the product name Instant Booking, which keeps both capitals. |
| Term | Tidewell pay | Tidewell Pay |  | Warning |  | Tidewell pay lets clients pay online. | Tidewell Pay lets clients pay online. | Tidewell (not TideWell), SmartCal (one word), Instant Booking, and Tidewell Pay. |
| Term | stripe | Stripe |  | Warning |  | stripe processes the payment. | Stripe processes the payment. | The payment processor is Stripe. |
| Word | simply | (delete) |  | Warning |  | Simply select a time. | Select a time. | No. Drop "simply". |
| Word | click | select |  | Warning | Half our customers use phones. | Click the appointment time. | Select the appointment time. | And we say "select", not "click", because half our customers are on phones. |
| Guideline |  |  | Use set up as a verb and setup as a noun. | Warning |  | Finish set up your calendar. | Finish setup, then set up your calendar. | "Set up" is the verb ("set up your calendar"). |
| Pattern | \b\d{1,2}(:\d{2})?[apAP][mM]\b | 3:00 PM |  | Error |  | The appointment is at 3pm. | The appointment is at 3:00 PM. | Don't write 3pm, 3:00pm or 15:00. |
| Pattern | \b(?:[01]\d|2[0-3]):[0-5]\d(?!\s[AP]M)\b | 3:00 PM |  | Error |  | The appointment is at 15:00. | The appointment is at 3:00 PM. | Don't write 3pm, 3:00pm or 15:00. |
| Pattern | \b\d{1,2}/\d{1,2}\b | June 4 |  | Error |  | The appointment is on 6/4. | The appointment is on June 4. | Spell out the month in dates (June 4), never 6/4. |
| Guideline |  |  | Start task headings with a verb. | Warning |  | How to add a staff member | Add a staff member | Start them with a verb when the article is a task ("Add a staff member"). |
| Guideline |  |  | Use sentence case in headings. | Warning |  | Add A Staff Member | Add a staff member | Use sentence case. |
| Guideline |  |  | Leave question marks out of headings. | Warning |  | Add a staff member? | Add a staff member | No question marks in headings. |
| Guideline |  |  | Use contractions to make the writing friendlier. | Warning | It reads friendlier. | Do not select a time. | Don't select a time. | "Don't" reads friendlier than "do not". |
| Guideline |  |  | Write do not in full in warnings about losing data. | Warning |  | Don't delete your data. | Do not delete your data. | The exception is warnings about losing data, where you write "do not" in full. |
| Word | Guarantee | (delete) |  | Error | Legal prohibits these terms. | We guarantee your appointment will be available. | Your appointment will be available. | "Guarantee" and "HIPAA compliant". |
| Word | HIPAA compliant | (delete) |  | Error | Legal prohibits these terms. | Our service is HIPAA compliant. | Our service helps you manage appointments. | "Guarantee" and "HIPAA compliant". |
| Guideline |  |  | Use unlimited only when the plan truly has no limit. | Warning |  | This plan includes unlimited appointments. | This plan includes unlimited appointments when it has no limit. | Also avoid "unlimited" unless the plan really has no limit. |
| Guideline |  |  | Refer to the hamburger or kebab as the menu icon. | Warning |  | Select the hamburger to open the menu. | Select the menu icon to open the menu. | Say "the menu icon", not "the hamburger" or "the kebab". |
| Guideline |  |  | Refer to the cog or gear as the settings icon. | Warning |  | Select the gear to change your settings. | Select the settings icon to change your settings. | Say "the settings icon", not "the cog" or "the gear". |
| Guideline |  |  | Use numerals for numbers, including one to nine, except when a sentence starts with a number. | Warning |  | I have one appointment today. | I have 1 appointment today. | Numerals for everything, including one to nine, except when a sentence starts with a number. |
| Guideline |  |  | Apologize once, say what happened, and say what you are doing. | Warning |  | We apologize repeatedly but do not explain the outage or our response. | We apologize once, explain the outage, and say what we are doing. | Apologize once, say what happened, say what we're doing. |
| Guideline |  |  | Promise a date only when engineering has given you one. | Error |  | The issue will be fixed tomorrow. | Engineering says the issue will be fixed tomorrow. | Don't promise a date unless engineering gave you one. |
```