```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Term | Brightline, brightline, Bright Line |  BrightLine |  | Warning |  | Install the Brightline app. | Install the BrightLine app. | BrightLine |
| Term | BrightLine hub, Bright Line Hub | BrightLine Hub |  | Warning |  | Connect the BrightLine hub to power. | Connect the BrightLine Hub to power. | BrightLine Hub |
| Term | Meshlink, meshlink, Mesh Link | MeshLink |  | Warning |  | Enable Meshlink in the settings. | Enable MeshLink in the settings. | MeshLink |
| Term | firm ware | firmware |  | Error |  | Update the firm ware today. | Update the firmware today. | firmware (never "firm ware") |
| Term | ethernet | Ethernet |  | Warning |  | Plug in the ethernet cable. | Plug in the Ethernet cable. | Ethernet |
| Term | IPV6, ipv6, Ipv6 | IPv6 |  | Warning |  | The router supports IPV6. | The router supports IPv6. | IPv6 |
| Term | QOS, qos, Qos | QoS |  | Warning |  | Turn on QOS for video calls. | Turn on QoS for video calls. | QoS |
| Term | Lan, lan | LAN |  | Warning |  | Connect the device to the Lan. | Connect the device to the LAN. | LAN |
| Term | USB-c, USBC, USB C | USB-C |  | Warning |  | Use the USB-c port. | Use the USB-C port. | USB-C |
| Word | as you know |  |  | Warning |  | As you know, the hub restarts nightly. | The hub restarts nightly. | "as you know" |
| Word | needless to say |  |  | Warning |  | Needless to say, you should save your settings. | Save your settings. | "needless to say" |
| Word | in the event that | if |  | Warning |  | Call support in the event that the light stays red. | Call support if the light stays red. | "in the event that" (say "if") |
| Word | at this point in time | now |  | Warning |  | The router is ready at this point in time. | The router is ready now. | "at this point in time" (say "now") |
| Word | due to the fact that | because |  | Warning |  | The light is red due to the fact that the link is down. | The light is red because the link is down. | "due to the fact that" (say "because") |
| Word | it should be noted that | (delete) |  | Warning |  | It should be noted that the hub needs power. | The hub needs power. | "it should be noted that" (delete) |
| Word | very |  |  | Warning |  | The router is very fast. | The router is fast. | "very" |
| Word | basically |  |  | Warning |  | Basically, the hub restarts the router. | The hub restarts the router. | "basically" |
| Word | reboot | restart |  | Warning |  | Press the button to reboot the router. | Press the button to restart the router. | "reboot" (say "restart") |
| Word | kill | stop |  | Warning |  | You can kill the process from the menu. | You can stop the process from the menu. | "kill" (say "stop") |
| Word | dummy | placeholder |  | Warning |  | Enter a dummy value in the field. | Enter a placeholder value in the field. | "dummy" (say "placeholder") |
| Pattern | \band/or\b |  |  | Warning |  | Use Wi-Fi and/or Ethernet. | Use Wi-Fi, Ethernet, or both. | "and/or" |
| Pattern | \betc\. |  |  | Suggestion |  | The router supports Wi-Fi, Ethernet, etc. | The router supports Wi-Fi, Ethernet, and USB-C. | "etc." - consider listing the items instead |
| Pattern | \s\s |  |  | Warning |  | Restart  the router. | Restart the router. | no double spaces |
| Pattern | \bversion\s\d+\.\d+ |  |  | Error |  | Update to version 2.4 today. | Update to v2.4 today. | version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Pattern | \bV\d+\.\d+ |  |  | Error |  | Update to V2.4 today. | Update to v2.4 today. | version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Pattern | \bver\.\s\d+\.\d+ |  |  | Error |  | Update to ver. 2.4 today. | Update to v2.4 today. | version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Guideline |  |  | Write IP addresses in code font. | Warning |  | Open 192.168.1.1 in your browser. | Open `192.168.1.1` in your browser. | IP addresses in code font |
| Pattern | \b\d+[KMG]bps\b |  |  | Warning |  | The port runs at 100Mbps. | The port runs at 100 Mbps. | speeds: number, space, unit (100 Mbps, not 100Mbps) |
| Pattern | \d\s% |  |  | Warning |  | Battery is at 50 %. | Battery is at 50%. | no space before a percent sign (50%, not 50 %) |
| Pattern | \b\d{1,2}(:\d{2})?\s?[AaPp][Mm]\b |  |  | Error |  | The backup runs at 5pm. | The backup runs at 17:00. | times use 24-hour clock HH:MM, never "5pm" |
| Pattern | !! |  |  | Error |  | Restart now!! | Restart now. | no "!!" ever |
| Pattern | :\d{4,5}\b |  |  | Warning |  | Open the admin page on :8080. | Open the admin page on port 8080. | ports written "port 8080", not ":8080" |
```