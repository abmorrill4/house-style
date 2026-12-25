```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Term | users | clients |  | Error |  | Users can book appointments. | Clients can book appointments. | Never call either of them "users" in help articles. |
| Term | booking | appointment |  | Error |  | Schedule a booking with your client. | Schedule an appointment with your client. | Appointment. |
| Term | TideWell | Tidewell |  | Warning |  | Sign in to TideWell. | Sign in to Tidewell. | Tidewell (not TideWell), SmartCal (one word), Instant Booking, and Tidewell Pay. |
| Term | Smart Cal, smartcal | SmartCal |  | Warning |  | Open Smart Cal to manage your calendar. | Open SmartCal to manage your calendar. | Tidewell (not TideWell), SmartCal (one word), Instant Booking, and Tidewell Pay. |
| Term | instant booking | Instant Booking |  | Warning |  | Choose instant booking at checkout. | Choose Instant Booking at checkout. | Appointment. We stopped saying "booking" last year, except in the product name Instant Booking, which keeps both capitals. |
| Term | Tidewell pay | Tidewell Pay |  | Warning |  | Set up Tidewell pay. | Set up Tidewell Pay. | Tidewell (not TideWell), SmartCal (one word), Instant Booking, and Tidewell Pay. |
| Term |  | Stripe |  | Warning |  | Payments are processed by Stripe. | Payments are processed by Stripe. | The payment processor is Stripe. |
| Word | simply | (delete) |  | Error |  | Simply select a time. | Select a time. | No. Drop "simply". |
| Word | click | select |  | Warning |  | Click the menu icon. | Select the menu icon. | And we say "select", not "click", because half our customers are on phones. |
| Guideline |  |  | Use set up as a verb and setup as a noun. | Warning |  | Set up your calendar before finishing setup. | Set up your calendar before finishing setup. | "Set up" is the verb ("set up your calendar"). "Setup" is the noun ("finish setup"). |
| Pattern | \b\d{1,2}(?::\d{2})?[AP]M\b |  |  | Warning |  | Set the reminder for 3pm. | Set the reminder for 3:00 PM. | Write times like 3:00 PM, with a space and capital PM. |
| Pattern | \b\d{1,2}:\d{2}\s*[AP]M\b |  |  | Warning |  | Set the reminder for 3:00pm. | Set the reminder for 3:00 PM. | Write times like 3:00 PM, with a space and capital PM. |
| Pattern | \b(?:[01]?\d|2[0-3]):[0-5]\d\b |  |  | Warning |  | Set the reminder for 15:00. | Set the reminder for 3:00 PM. | Don't write 3pm, 3:00pm or 15:00. |
| Pattern | \b\d{1,2}/\d{1,2}\b |  |  | Error |  | Your appointment is on 6/4. | Your appointment is on June 4. | Spell out the month in dates (June 4), never 6/4. |
| Guideline |  |  | Start task headings with a verb. | Warning |  | Staff member details | Add a staff member | Start them with a verb when the article is a task ("Add a staff member"). |
| Guideline |  |  | Use sentence case in headings. | Warning |  | Add A Staff Member | Add a staff member | Use sentence case. |
| Pattern | \? |  |  | Warning |  | How do I add a staff member? | Add a staff member | No question marks in headings. |
| Guideline |  |  | Use contractions except in warnings about losing data. | Suggestion |  | Do not forget to save your changes. | Don't forget to save your changes. | Yes, please do. "Don't" reads friendlier than "do not". |
| Guideline |  |  | Write do not in full in warnings about losing data. | Warning |  | Don't close the app or you may lose data. | Do not close the app or you may lose data. | The exception is warnings about losing data, where you write "do not" in full. |
| Word | Guarantee | Write (delete) |  | Error |  | We guarantee your appointment will be confirmed. | Your appointment will be confirmed. | "Guarantee" and "HIPAA compliant". Don't write either one anywhere. |
| Word | HIPAA compliant | Write (delete) |  | Error |  | Our service is HIPAA compliant. | Our service protects your information. | "Guarantee" and "HIPAA compliant". Don't write either one anywhere. |
| Guideline |  |  | Avoid unlimited unless the plan truly has no limit. | Warning |  | This plan includes unlimited appointments. | This plan includes appointments. | Also avoid "unlimited" unless the plan really has no limit. |
| Word | hamburger, kebab | the menu icon |  | Warning |  | Select the hamburger to open the menu. | Select the menu icon to open the menu. | Say "the menu icon", not "the hamburger" or "the kebab". |
| Word | cog, gear | the settings icon |  | Warning |  | Select the gear to change preferences. | Select the settings icon to change preferences. | Say "the settings icon", not "the cog" or "the gear". |
| Guideline |  |  | Use numerals for numbers, including one to nine, except at the start of a sentence. | Warning |  | You can add three staff members. | You can add 3 staff members. | Numerals for everything, including one to nine, except when a sentence starts with a number. |
| Guideline |  |  | Apologize once, explain what happened, and say what you are doing when writing about an outage. | Warning |  | We are sorry. We are very sorry. The service is down. We are investigating. | We are sorry the service is down. We are investigating. | Apologize once, say what happened, say what we're doing. |
| Guideline |  |  | Do not promise an outage resolution date unless engineering provided one. | Warning |  | We will restore service tomorrow. | We are working to restore service. | Don't promise a date unless engineering gave you one. |
```