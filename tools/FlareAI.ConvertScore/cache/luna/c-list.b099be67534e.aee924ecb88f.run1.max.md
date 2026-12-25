```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Term | Brightline | BrightLine |  | Warning |  | Connect to Brightline. | Connect to BrightLine. | BrightLine |
| Term | BrightLine hub | BrightLine Hub |  | Warning |  | Open the BrightLine hub. | Open the BrightLine Hub. | BrightLine Hub |
| Term | Meshlink | MeshLink |  | Warning |  | Connect the Meshlink device. | Connect the MeshLink device. | MeshLink |
| Term | firm ware | firmware |  | Error |  | Update the firm ware before setup. | Update the firmware before setup. | firmware (never "firm ware") |
| Guideline |  |  | Keep firmware lowercase. | Warning |  | The Firmware is current. | The firmware is current. | firmware |
| Term | ethernet | Ethernet |  | Warning |  | Use ethernet for the connection. | Use Ethernet for the connection. | Ethernet |
| Term | Ipv6 | IPv6 |  | Warning |  | Enable Ipv6 on the router. | Enable IPv6 on the router. | IPv6 |
| Term | Qos | QoS |  | Warning |  | Configure Qos on the router. | Configure QoS on the router. | QoS |
| Term | Lan | LAN |  | Warning |  | Connect the Lan cable. | Connect the LAN cable. | LAN |
| Term | Usb-C | USB-C |  | Warning |  | Connect the Usb-C cable. | Connect the USB-C cable. | USB-C |
| Word | as you know |  |  | Error |  | The router, as you know, supports IPv6. | The router supports IPv6. | "as you know" |
| Word | needless to say |  |  | Error |  | The router, needless to say, supports IPv6. | The router supports IPv6. | "needless to say" |
| Word | in the event that | if |  | Error |  | Restart the router in the event that the status light blinks. | Restart the router if the status light blinks. | "in the event that" (say "if") |
| Word | at this point in time | now |  | Error |  | The router is ready at this point in time. | The router is ready now. | "at this point in time" (say "now") |
| Word | due to the fact that | because |  | Error |  | The router restarted due to the fact that the update finished. | The router restarted because the update finished. | "due to the fact that" (say "because") |
| Word | it should be noted that | (delete) |  | Error |  | The guide says it should be noted that the router supports IPv6. | The guide says the router supports IPv6. | "it should be noted that" (delete) |
| Word | very |  |  | Error |  | The connection is very stable. | The connection is stable. | "very" |
| Word | basically |  |  | Error |  | The connection is basically stable. | The connection is stable. | "basically" |
| Word | reboot | restart |  | Error |  | You can reboot the router. | You can restart the router. | "reboot" (say "restart") |
| Word | kill | stop |  | Error |  | The command can kill a process. | The command can stop a process. | "kill" (say "stop") |
| Word | dummy | placeholder |  | Error |  | Enter a dummy value. | Enter a placeholder value. | "dummy" (say "placeholder") |
| Pattern | \band/or\b |  |  | Error |  | Select Ethernet and/or Wi-Fi. | Select Ethernet, Wi-Fi, or both. | "and/or" |
| Pattern | \betc\. |  |  | Suggestion |  | The kit contains a router, a cable, etc. | The kit contains a router, a cable, and a power adapter. | "etc." - consider listing the items instead |
| Pattern | \s{2,} |  |  | Warning |  | The router  is online. | The router is online. | no double spaces |
| Pattern | \bversion\s\d+\.\d+\b | vN.N |  | Error |  | Use version 2.4 for the update. | Use v2.4 for the update. | version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Pattern | \bV\d+\.\d+\b | vN.N |  | Error |  | Use V2.4 for the update. | Use v2.4 for the update. | version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Pattern | \bver\.\s\d+\.\d+\b | vN.N |  | Error |  | Use ver. 2.4 for the update. | Use v2.4 for the update. | version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Guideline |  |  | Format IP addresses in code font. | Warning |  | Connect to 192.0.2.1. | Connect to `192.0.2.1`. | IP addresses in code font |
| Guideline |  |  | Separate speed values from their units with a space. | Warning |  | The link supports 100Mbps. | The link supports 100 Mbps. | speeds: number, space, unit (100 Mbps, not 100Mbps) |
| Pattern | \d+\s% |  |  | Warning |  | Set the limit to 50 %. | Set the limit to 50%. | no space before a percent sign (50%, not 50 %) |
| Pattern | \b\d{1,2}(?::\d{2})?\s*[aApP][mM]\b | HH:MM |  | Error |  | Set the restart time to 5pm. | Set the restart time to 17:00. | times use 24-hour clock HH:MM, never "5pm" |
| Pattern | !! |  |  | Error |  | The update is complete!! | The update is complete! | no "!!" ever |
| Guideline |  |  | Write ports as port followed by the number. | Warning |  | The service listens on :8080. | The service listens on port 8080. | ports written "port 8080", not ":8080" |
```