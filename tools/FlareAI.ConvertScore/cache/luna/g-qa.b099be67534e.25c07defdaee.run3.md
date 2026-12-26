```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Call the businesses that pay Tidewell customers. | Warning |  | The customer booked an appointment. | The customer booked an appointment. | "Customers" are the businesses that pay us. |
| Guideline |  |  | Call the people who book appointments with businesses clients. | Warning |  | The client booked an appointment. | The client booked an appointment. | The people who book appointments with them are "clients". |
| Guideline |  |  | Never call customers or clients users in help articles. | Error |  | Users can book appointments with a business. | Clients can book appointments with a business. | Never call either of them "users" in help articles. |
| Guideline |  |  | Use appointment instead of booking except in the product name Instant Booking. | Warning |  | The booking is at 3:00 PM. | The appointment is at 3:00 PM. | Appointment. We stopped saying "booking" last year, except in the product name Instant Booking, which keeps both capitals. |
| Term | TideWell | Tidewell |  | Error |  | TideWell helps manage appointments. | Tidewell helps manage appointments. | Tidewell (not TideWell), SmartCal (one word), Instant Booking, and Tidewell Pay. |
| Term | Smart Cal | SmartCal |  | Error |  | Open Smart Cal to continue. | Open SmartCal to continue. | Tidewell (not TideWell), SmartCal (one word), Instant Booking, and Tidewell Pay. |
| Term | instant booking, Instant booking | Instant Booking |  | Error |  | Open Instant booking to continue. | Open Instant Booking to continue. | Instant Booking, which keeps both capitals. |
| Term | Tidewell pay | Tidewell Pay |  | Error |  | Open Tidewell pay to continue. | Open Tidewell Pay to continue. | Tidewell (not TideWell), SmartCal (one word), Instant Booking, and Tidewell Pay. |
| Term | stripe | Stripe |  | Error |  | Payments are processed by stripe. | Payments are processed by Stripe. | The payment processor is Stripe. |
| Word | simply | (delete) |  | Error |  | Simply select Save to continue. | Select Save to continue. | No. Drop "simply". |
| Word | click | select |  | Error | Half our customers are on phones. | Click Save to continue. | Select Save to continue. | And we say "select", not "click", because half our customers are on phones. |
| Guideline |  |  | Use set up as a verb and setup as a noun. | Warning |  | Set up is complete. | Setup is complete. | "Set up" is the verb ("set up your calendar"). "Setup" is the noun ("finish setup"). |
| Pattern | \b\d{1,2}(?::\d{2})?pm\b |  |  | Error |  | The call is at 3:00pm. | The call is at 3:00 PM. | Don't write 3pm, 3:00pm or 15:00. |
| Pattern | \b(?:[01]?\d|2[0-3]):[0-5]\d(?!\s*[AP]M)\b |  |  | Error |  | The call is at 15:00. | The call is at 3:00 PM. | Don't write 3pm, 3:00pm or 15:00. |
| Pattern | \b\d{1,2}:\d{2}(?=PM\b) |  |  | Warning |  | The call is at 3:00PM. | The call is at 3:00 PM. | Write times like 3:00 PM, with a space and capital PM. |
| Guideline |  |  | Spell out the month in dates. | Error |  | The appointment is on 6/4. | The appointment is on June 4. | Spell out the month in dates (June 4), never 6/4. |
| Pattern | \b\d{1,2}/\d{1,2}\b |  |  | Error |  | The appointment is on 6/4. | The appointment is on June 4. | Spell out the month in dates (June 4), never 6/4. |
| Guideline |  |  | Start task headings with a verb. | Warning |  | A staff member can be added | Add a staff member | Start them with a verb when the article is a task ("Add a staff member"). |
| Guideline |  |  | Use sentence case in headings. | Warning |  | Add A Staff Member | Add a staff member | Use sentence case. |
| Guideline |  |  | Don't use question marks in headings. | Warning |  | How do I add a staff member? | Add a staff member | No question marks in headings. |
| Guideline |  |  | Use contractions to keep the tone friendly. | Suggestion | Contractions read friendlier. | Do not select Save. | Don't select Save. | "Don't" reads friendlier than "do not". |
| Guideline |  |  | Write do not in full in warnings about losing data. | Error |  | Do not close the app or you may lose data. | Do not close the app or you may lose data. | The exception is warnings about losing data, where you write "do not" in full. |
| Word | Guarantee | (delete) |  | Error |  | We offer a Guarantee for every appointment. | We offer coverage for every appointment. | "Guarantee" and "HIPAA compliant". Don't write either one anywhere. |
| Word | HIPAA compliant | (delete) |  | Error |  | The service is HIPAA compliant. | The service protects your information. | "Guarantee" and "HIPAA compliant". Don't write either one anywhere. |
| Guideline |  |  | Avoid unlimited unless the plan really has no limit. | Warning |  | This plan includes unlimited appointments. | This plan includes many appointments. | Also avoid "unlimited" unless the plan really has no limit. |
| Guideline |  |  | Say the menu icon, not the hamburger or the kebab. | Warning |  | Select the hamburger to open the menu. | Select the menu icon to open the menu. | Say "the menu icon", not "the hamburger" or "the kebab". |
| Guideline |  |  | Say the settings icon, not the cog or the gear. | Warning |  | Select the gear to open settings. | Select the settings icon to open settings. | Say "the settings icon", not "the cog" or "the gear". |
| Guideline |  |  | Use numerals except when a sentence starts with a number. | Warning |  | You can add one staff member. | You can add 1 staff member. | Numerals for everything, including one to nine, except when a sentence starts with a number. |
| Guideline |  |  | Apologize once, say what happened, and say what you're doing. | Warning |  | We apologize. We are sorry. The service is down. We are fixing it. | We apologize for the outage. The service is down, and we are fixing it. | Apologize once, say what happened, say what we're doing. |
| Guideline |  |  | Don't promise a date unless engineering gave you one. | Error |  | We will fix this by Friday. | We are working to fix this. | Don't promise a date unless engineering gave you one. |
```