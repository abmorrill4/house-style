```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Term | Brightline, brightline, Bright Line | BrightLine |  | Warning |  | Connect the Brightline router. | Connect the BrightLine router. | BrightLine |
| Term | Brightline Hub, BrightLine hub, Bright Line Hub | BrightLine Hub |  | Warning |  | Open the BrightLine hub app. | Open the BrightLine Hub app. | BrightLine Hub |
| Term | Meshlink, meshlink, Mesh Link | MeshLink |  | Warning |  | Enable Meshlink on the router. | Enable MeshLink on the router. | MeshLink |
| Term | firm ware | firmware |  | Error |  | Update the firm ware first. | Update the firmware first. | firmware (never "firm ware") |
| Term | ethernet | Ethernet |  | Warning |  | Plug in the ethernet cable. | Plug in the Ethernet cable. | Ethernet |
| Term | IPV6, Ipv6, ipv6 | IPv6 |  | Warning |  | Turn on IPV6 support. | Turn on IPv6 support. | IPv6 |
| Term | QOS, Qos, qos | QoS |  | Warning |  | Configure QOS rules. | Configure QoS rules. | QoS |
| Term | Lan, lan | LAN |  | Warning |  | Connect the cable to the Lan port. | Connect the cable to the LAN port. | LAN |
| Term | USB-c, usb-c, USBC | USB-C |  | Warning |  | Use the USBC port. | Use the USB-C port. | USB-C |
| Word | as you know |  |  | Warning |  | The router, as you know, restarts nightly. | The router restarts nightly. | "as you know" |
| Word | needless to say |  |  | Warning |  | This is, needless to say, important. | This is important. | "needless to say" |
| Word | in the event that | if |  | Warning |  | Call support in the event that the router fails. | Call support if the router fails. | "in the event that" (say "if") |
| Word | at this point in time | now |  | Warning |  | Restart the router at this point in time. | Restart the router now. | "at this point in time" (say "now") |
| Word | due to the fact that | because |  | Warning |  | The light is red due to the fact that the link is down. | The light is red because the link is down. | "due to the fact that" (say "because") |
| Word | it should be noted that | (delete) |  | Warning |  | Be aware: it should be noted that the router restarts. | Be aware: the router restarts. | "it should be noted that" (delete) |
| Word | very |  |  | Warning |  | The signal is very weak. | The signal is weak. | "very" |
| Word | basically |  |  | Warning |  | The router basically restarts itself. | The router restarts itself. | "basically" |
| Word | reboot | restart |  | Warning |  | Press the button to reboot the router. | Press the button to restart the router. | "reboot" (say "restart") |
| Word | kill | stop |  | Warning |  | Use the command to kill the process. | Use the command to stop the process. | "kill" (say "stop") |
| Word | dummy | placeholder |  | Warning |  | Enter a dummy password. | Enter a placeholder password. | "dummy" (say "placeholder") |
| Pattern | \band/or\b |  |  | Warning |  | Select Wi-Fi and/or Ethernet. | Select Wi-Fi or Ethernet. | "and/or" |
| Pattern | \betc\. |  |  | Suggestion |  | Connect phones, laptops, etc. | Connect phones and laptops. | "etc." - consider listing the items instead |
| Pattern | \s{2,} |  |  | Warning |  | Click  Save. | Click Save. | no double spaces |
| Pattern | \bversion\s\d+\.\d+ |  |  | Error |  | Upgrade to version 2.4 today. | Upgrade to v2.4 today. | version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Pattern | \bV\d+\.\d+ |  |  | Error |  | Upgrade to V2.4 today. | Upgrade to v2.4 today. | version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Pattern | \bver\.\s\d+\.\d+ |  |  | Error |  | Upgrade to ver. 2.4 today. | Upgrade to v2.4 today. | version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Guideline |  |  | Put IP addresses in code font. | Warning |  | Open 192.168.1.1 in a browser. | Open `192.168.1.1` in a browser. | IP addresses in code font |
| Pattern | \d[KMGT]bps\b |  |  | Warning |  | The port supports 100Mbps. | The port supports 100 Mbps. | speeds: number, space, unit (100 Mbps, not 100Mbps) |
| Pattern | \d\s% |  |  | Warning |  | The battery is at 50 %. | The battery is at 50%. | no space before a percent sign (50%, not 50 %) |
| Pattern | \b\d{1,2}\s?[apAP][mM]\b |  |  | Error |  | Restart the router at 5pm. | Restart the router at 17:00. | times use 24-hour clock HH:MM, never "5pm" |
| Pattern | !! |  |  | Error |  | Setup is complete!! | Setup is complete. | no "!!" ever |
| Pattern | \w:\d{4,5}\b |  |  | Warning |  | Open 192.168.1.1:8080 in a browser. | Open `192.168.1.1` on port 8080 in a browser. | ports written "port 8080", not ":8080" |
```