```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Term | brightline, Brightline | BrightLine |  | Warning |  | The brightline router is ready. | The BrightLine router is ready. | BrightLine |
| Term | Brightline Hub, brightline hub | BrightLine Hub |  | Warning |  | Open the Brightline Hub. | Open the BrightLine Hub. | BrightLine Hub |
| Term | Meshlink, meshlink | MeshLink |  | Warning |  | Connect to Meshlink. | Connect to MeshLink. | MeshLink |
| Term | firm ware | firmware |  | Error |  | Update the firm ware. | Update the firmware. | firmware (never "firm ware") |
| Guideline |  |  | Keep firmware lowercase. | Warning |  | Firmware is up to date. | The firmware is up to date. | firmware (never "firm ware") |
| Term | ethernet | Ethernet |  | Warning |  | Connect the ethernet cable. | Connect the Ethernet cable. | Ethernet |
| Term | Ipv6, ipv6 | IPv6 |  | Warning |  | Enable Ipv6. | Enable IPv6. | IPv6 |
| Term | Qos, qos | QoS |  | Warning |  | Check the Qos settings. | Check the QoS settings. | QoS |
| Term | Lan, lan | LAN |  | Warning |  | Connect to the Lan. | Connect to the LAN. | LAN |
| Term | usb-c, USB c | USB-C |  | Warning |  | Use the usb-c port. | Use the USB-C port. | USB-C |
| Word | as you know |  |  | Warning |  | As you know, the router is online. | The router is online. | "as you know" |
| Word | needless to say |  |  | Warning |  | Needless to say, save your settings. | Save your settings. | "needless to say" |
| Word | in the event that | if |  | Warning |  | In the event that the light blinks, restart the router. | If the light blinks, restart the router. | "in the event that" (say "if") |
| Word | at this point in time | now |  | Warning |  | At this point in time, the router is ready. | Now, the router is ready. | "at this point in time" (say "now") |
| Word | due to the fact that | because |  | Warning |  | The connection failed due to the fact that the cable is loose. | The connection failed because the cable is loose. | "due to the fact that" (say "because") |
| Word | it should be noted that | (delete) |  | Warning |  | It should be noted that the router needs power. | The router needs power. | "it should be noted that" (delete) |
| Word | very |  |  | Warning |  | The signal is very strong. | The signal is strong. | "very" |
| Word | basically |  |  | Warning |  | The router basically connects to the network. | The router connects to the network. | "basically" |
| Word | reboot | restart |  | Warning |  | Reboot the router. | Restart the router. | "reboot" (say "restart") |
| Word | kill | stop |  | Warning |  | Kill the process. | Stop the process. | "kill" (say "stop") |
| Word | dummy | placeholder |  | Warning |  | Enter a dummy value. | Enter a placeholder value. | "dummy" (say "placeholder") |
| Word | and/or |  |  | Warning |  | Connect the router and/or the hub. | Connect the router or the hub. | "and/or" |
| Guideline |  |  | Consider listing the items instead of using etc. | Suggestion |  | Connect the router, hub, etc. | Connect the router and hub. | "etc." - consider listing the items instead |
| Pattern | \s{2,} |  |  | Warning |  | The router  is online. | The router is online. | - no double spaces |
| Pattern | \bversion\s+\d+\.\d+\b | vN.N |  | Error |  | Install version 2.4 now. | Install v2.4 now. | - version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Pattern | \bV\d+\.\d+\b | vN.N |  | Error |  | Install V2.4 now. | Install v2.4 now. | - version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Pattern | \bver\.\s+\d+\.\d+\b | vN.N |  | Error |  | Install ver. 2.4 now. | Install v2.4 now. | - version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Pattern | (?<!`)\\b(?:\d{1,3}\.){3}\d{1,3}\b(?!`) | `192.0.2.1` |  | Warning |  | Set the router to 192.0.2.1. | Set the router to `192.0.2.1`. | - IP addresses in code font |
| Pattern | \b\d+(?:\.\d+)?(?=[A-Za-z]+bps\b) |  |  | Warning |  | The link speed is 100Mbps. | The link speed is 100 Mbps. | - speeds: number, space, unit (100 Mbps, not 100Mbps) |
| Pattern | \b\d+(?:\.\d+)?\s+% |  |  | Warning |  | The battery is at 50 %. | The battery is at 50%. | - no space before a percent sign (50%, not 50 %) |
| Pattern | \b\d{1,2}\s?(?:am\|pm)\b | HH:MM |  | Error |  | The update starts at 5pm. | The update starts at 17:00. | - times use 24-hour clock HH:MM, never "5pm" |
| Pattern | !! | ! |  | Error |  | The router is ready!! | The router is ready! | - no "!!" ever |
| Pattern | :\d+\b | port N |  | Warning |  | Connect to :8080. | Connect to port 8080. | - ports written "port 8080", not ":8080" |
```