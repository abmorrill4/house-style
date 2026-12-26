```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Term | Brightline, brightline, Bright Line | BrightLine |  | Warning |  | Brightline routers are easy to set up. | BrightLine routers are easy to set up. | BrightLine |
| Term | Brightline Hub, BrightLine hub | BrightLine Hub |  | Warning |  | Open the BrightLine hub app. | Open the BrightLine Hub app. | BrightLine Hub |
| Term | Meshlink, meshlink, Mesh Link | MeshLink |  | Warning |  | Turn on Meshlink in the settings. | Turn on MeshLink in the settings. | MeshLink |
| Term | firm ware | firmware |  | Error |  | Update the firm ware before you start. | Update the firmware before you start. | firmware (never "firm ware") |
| Term | ethernet | Ethernet |  | Warning |  | Plug in the ethernet cable. | Plug in the Ethernet cable. | Ethernet |
| Term | IPV6, Ipv6, ipv6 | IPv6 |  | Warning |  | Enable IPV6 on the router. | Enable IPv6 on the router. | IPv6 |
| Term | QOS, qos, Qos | QoS |  | Warning |  | Configure QOS for video calls. | Configure QoS for video calls. | QoS |
| Term | lan, Lan | LAN |  | Warning |  | Connect the device to the lan. | Connect the device to the LAN. | LAN |
| Term | USB-c, usb-c, USBC | USB-C |  | Warning |  | Connect the cable to the USB-c port. | Connect the cable to the USB-C port. | USB-C |
| Word | as you know |  |  | Warning |  | The hub, as you know, has two ports. | The hub has two ports. | "as you know" |
| Word | needless to say |  |  | Warning |  | Needless to say, you should save your changes. | Save your changes. | "needless to say" |
| Word | in the event that | if |  | Warning |  | Call support in the event that the light stays red. | Call support if the light stays red. | "in the event that" (say "if") |
| Word | at this point in time | now |  | Warning |  | The router is ready at this point in time. | The router is ready now. | "at this point in time" (say "now") |
| Word | due to the fact that | because |  | Warning |  | The light is red due to the fact that the cable is loose. | The light is red because the cable is loose. | "due to the fact that" (say "because") |
| Word | it should be noted that | (delete) |  | Warning |  | It should be noted that the hub needs power. | The hub needs power. | "it should be noted that" (delete) |
| Word | very |  |  | Warning |  | The setup is very easy. | The setup is easy. | "very" |
| Word | basically |  |  | Warning |  | Basically, you restart the router. | Restart the router. | "basically" |
| Word | reboot | restart |  | Warning |  | Reboot the router. | Restart the router. | "reboot" (say "restart") |
| Word | kill | stop |  | Warning |  | Kill the process from the menu. | Stop the process from the menu. | "kill" (say "stop") |
| Word | dummy | placeholder |  | Warning |  | Enter a dummy password. | Enter a placeholder password. | "dummy" (say "placeholder") |
| Pattern | \band/or\b |  |  | Warning |  | Press Save and/or Apply. | Press Save or Apply. | "and/or" |
| Pattern | \betc\. |  |  | Suggestion |  | The router supports Ethernet, USB-C, etc. | The router supports Ethernet, USB-C and LAN. | "etc." - consider listing the items instead |
| Pattern | \s\s |  |  | Warning |  | Click  Save to continue. | Click Save to continue. | no double spaces |
| Pattern | \bversion\s\d+\.\d+ |  |  | Error |  | Install version 2.4 now. | Install v2.4 now. | version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Pattern | \bV\d+\.\d+ |  |  | Error |  | Install V2.4 now. | Install v2.4 now. | version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Pattern | \bver\.\s\d+\.\d+ |  |  | Error |  | Install ver. 2.4 now. | Install v2.4 now. | version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Guideline |  |  | Write IP addresses in code font. | Warning |  | Open 192.168.1.1 in a browser. | Open `192.168.1.1` in a browser. | IP addresses in code font |
| Pattern | \b\d+[KMG]?bps\b |  |  | Warning |  | The port runs at 100Mbps. | The port runs at 100 Mbps. | speeds: number, space, unit (100 Mbps, not 100Mbps) |
| Pattern | \d\s% |  |  | Warning |  | Battery is at 50 %. | Battery is at 50%. | no space before a percent sign (50%, not 50 %) |
| Pattern | \b\d{1,2}\s?[apAP][mM]\b |  |  | Error |  | The backup runs at 5pm. | The backup runs at 17:00. | times use 24-hour clock HH:MM, never "5pm" |
| Pattern | !! |  |  | Error |  | Restart the router!! | Restart the router. | no "!!" ever |
| Pattern | :\d{4,5}\b |  |  | Warning |  | Open the interface on :8080. | Open the interface on port 8080. | ports written "port 8080", not ":8080" |
```