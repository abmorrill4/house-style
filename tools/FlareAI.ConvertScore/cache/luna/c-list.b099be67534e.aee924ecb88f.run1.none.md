```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Term |  | BrightLine |  | Error |  | Brightline connects to the router. | BrightLine connects to the router. | BrightLine |
| Term |  | BrightLine Hub |  | Error |  | Open Brightline Hub to manage the network. | Open BrightLine Hub to manage the network. | BrightLine Hub |
| Term |  | MeshLink |  | Error |  | Meshlink extends the wireless network. | MeshLink extends the wireless network. | MeshLink |
| Term | firm ware | firmware |  | Error |  | Update the firm ware before setup. | Update the firmware before setup. | firmware (never "firm ware") |
| Term |  | Ethernet |  | Error |  | Connect the router using ethernet. | Connect the router using Ethernet. | Ethernet |
| Term |  | IPv6 |  | Error |  | Enable Ipv6 in the network settings. | Enable IPv6 in the network settings. | IPv6 |
| Term |  | QoS |  | Error |  | Configure Qos for video calls. | Configure QoS for video calls. | QoS |
| Term |  | LAN |  | Error |  | Connect the computer to the Lan port. | Connect the computer to the LAN port. | LAN |
| Term |  | USB-C |  | Error |  | Use the Usb-C port to charge the device. | Use the USB-C port to charge the device. | USB-C |
| Word | as you know | Write (delete) |  | Warning |  | As you know, the router supports IPv6. | The router supports IPv6. | "as you know" |
| Word | needless to say | Write (delete) |  | Warning |  | Needless to say, save your settings. | Save your settings. | "needless to say" |
| Word | in the event that | if |  | Warning |  | In the event that the light flashes, restart the router. | If the light flashes, restart the router. | "in the event that" (say "if") |
| Word | at this point in time | now |  | Warning |  | At this point in time, the update is available. | Now, the update is available. | "at this point in time" (say "now") |
| Word | due to the fact that | because |  | Warning |  | Due to the fact that the signal is weak, move the router. | Because the signal is weak, move the router. | "due to the fact that" (say "because") |
| Word | it should be noted that | Write (delete) |  | Warning |  | It should be noted that the port is disabled. | The port is disabled. | "it should be noted that" (delete) |
| Word | very | Write (delete) |  | Warning |  | The signal is very weak. | The signal is weak. | "very" |
| Word | basically | Write (delete) |  | Warning |  | Basically, the router is ready. | The router is ready. | "basically" |
| Word | reboot | restart |  | Warning |  | Reboot the router to apply the update. | Restart the router to apply the update. | "reboot" (say "restart") |
| Word | kill | stop |  | Warning |  | Kill the connection before changing settings. | Stop the connection before changing settings. | "kill" (say "stop") |
| Word | dummy | placeholder |  | Warning |  | Enter a dummy value during setup. | Enter a placeholder value during setup. | "dummy" (say "placeholder") |
| Word | and/or | Write (delete) |  | Warning |  | Connect the router and/or the modem. | Connect the router or the modem. | "and/or" |
| Guideline |  |  | Consider listing the items instead of using etc. | Suggestion |  | The kit includes cables, adapters, etc. | The kit includes cables and adapters. | "etc." - consider listing the items instead |
| Pattern |  |  |  | Warning |  |Use two spaces between words. | Use one space between words. | - no double spaces |
| Pattern | \bversion\s+\d+\.\d+\b,\bV\d+\.\d+\b,\bver\.\s*\d+\.\d+\b | vN.N |  | Warning |  | Use version 2.4 to check compatibility. | Use v2.4 to check compatibility. | - version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Guideline |  |  | Format IP addresses in code font. | Warning |  | Enter 192.168.1.1 in the address bar. | Enter `192.168.1.1` in the address bar. | - IP addresses in code font |
| Pattern | \b\d+(?:\.\d+)?(?:Mbps|Gbps)\b |  |  | Warning |  | The speed is 100Mbps. | The speed is 100 Mbps. | - speeds: number, space, unit (100 Mbps, not 100Mbps) |
| Pattern | \b\d+(?:\.\d+)?\s+% |  |  | Warning |  | The signal strength is 50 %. | The signal strength is 50%. | - no space before a percent sign (50%, not 50 %) |
| Pattern | \b\d{1,2}(?:am|pm)\b |  |  | Warning |  | Set the schedule for 5pm. | Set the schedule for 17:00. | - times use 24-hour clock HH:MM, never "5pm" |
| Pattern | !! |  |  | Error |  | The update is complete!! | The update is complete. | - no "!!" ever |
| Pattern | :\d+\b | port N |  | Warning |  | Connect to :8080. | Connect to port 8080. | - ports written "port 8080", not ":8080" |
```