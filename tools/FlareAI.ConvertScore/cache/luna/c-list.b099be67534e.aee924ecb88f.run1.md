```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Term | Brightline | BrightLine |  | Warning | Use the exact spelling specified. | Brightline is the router brand. | BrightLine is the router brand. | BrightLine |
| Term | Brightline Hub | BrightLine Hub |  | Warning | Use the exact spelling specified. | Open Brightline Hub to manage the network. | Open BrightLine Hub to manage the network. | BrightLine Hub |
| Term | Meshlink | MeshLink |  | Warning | Use the exact spelling specified. | Meshlink extends the wireless network. | MeshLink extends the wireless network. | MeshLink |
| Term | firm ware | firmware |  | Error |  | Update the firm ware before setup. | Update the firmware before setup. | firmware (never "firm ware") |
| Term | ethernet | Ethernet |  | Warning | Use the exact spelling specified. | Connect the router with an ethernet cable. | Connect the router with an Ethernet cable. | Ethernet |
| Term | Ipv6 | IPv6 |  | Warning | Use the exact spelling specified. | Enable Ipv6 on the router. | Enable IPv6 on the router. | IPv6 |
| Term | Qos | QoS |  | Warning | Use the exact spelling specified. | Configure Qos for video traffic. | Configure QoS for video traffic. | QoS |
| Term | Lan | LAN |  | Warning | Use the exact spelling specified. | Connect the computer to the Lan port. | Connect the computer to the LAN port. | LAN |
| Term | Usb-C | USB-C |  | Warning | Use the exact spelling specified. | Connect the drive to the Usb-C port. | Connect the drive to the USB-C port. | USB-C |
| Word | as you know | Write (delete) |  | Error |  | As you know, the router needs power. | The router needs power. | "as you know" |
| Word | needless to say | Write (delete) |  | Error |  | Needless to say, save your settings. | Save your settings. | "needless to say" |
| Word | in the event that | if |  | Error |  | In the event that the light flashes, restart the router. | If the light flashes, restart the router. | "in the event that" (say "if") |
| Word | at this point in time | now |  | Error |  | At this point in time, the router is ready. | Now, the router is ready. | "at this point in time" (say "now") |
| Word | due to the fact that | because |  | Error |  | The connection dropped due to the fact that the cable was loose. | The connection dropped because the cable was loose. | "due to the fact that" (say "because") |
| Word | it should be noted that | Write (delete) |  | Error |  | It should be noted that the router is offline. | The router is offline. | "it should be noted that" (delete) |
| Word | very | Write (delete) |  | Error |  | The signal is very weak. | The signal is weak. | "very" |
| Word | basically | Write (delete) |  | Error |  | The router basically needs a restart. | The router needs a restart. | "basically" |
| Word | reboot | restart |  | Error |  | Reboot the router to apply the change. | Restart the router to apply the change. | "reboot" (say "restart") |
| Word | kill | stop |  | Error |  | Kill the connection before changing settings. | Stop the connection before changing settings. | "kill" (say "stop") |
| Word | dummy | placeholder |  | Error |  | Enter a dummy value in this field. | Enter a placeholder value in this field. | "dummy" (say "placeholder") |
| Pattern | \band/or\b |  |  | Error |  | Connect the router and/or the modem. | Connect the router and the modem. | "and/or" |
| Pattern | \betc\. |  |  | Suggestion |  | The box contains cables, adapters, etc. | The box contains cables, adapters, and power supplies. | "etc." - consider listing the items instead |
| Pattern | \s{2} |  |  | Warning |  | Restart the  router to apply the change. | Restart the router to apply the change. | no double spaces |
| Pattern | \b(?:version\s+\d+\.\d+|V\d+\.\d+|ver\.\s*\d+\.\d+)\b | vN.N |  | Error |  | Install version 2.4 before setup. | Install v2.4 before setup. | version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Guideline |  |  | Format IP addresses in code font. | Warning |  | Enter the IP address 192.0.2.1 in the field. | Enter the IP address `192.0.2.1` in the field. | IP addresses in code font |
| Pattern | \b\d+(?:\.\d+)?[A-Za-z]+\b |  |  | Warning |  | Set the speed to 100Mbps. | Set the speed to 100 Mbps. | speeds: number, space, unit (100 Mbps, not 100Mbps) |
| Pattern | \s% |  |  | Warning |  | Set the threshold to 50 %. | Set the threshold to 50%. | no space before a percent sign (50%, not 50 %) |
| Pattern | \b\d{1,2}\s?[aApP][mM]\b | HH:MM |  | Error |  | Set the timer for 5pm. | Set the timer for 17:00. | times use 24-hour clock HH:MM, never "5pm" |
| Pattern | !! |  |  | Error |  | The router is ready!! | The router is ready. | no "!!" ever |
| Pattern | :\d+\b | port N |  | Warning |  | Connect to :8080 to open the router page. | Connect to port 8080 to open the router page. | ports written "port 8080", not ":8080" |
```