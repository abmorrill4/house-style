```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Term | brightline | BrightLine |  | Warning |  | brightline connects to the router. | BrightLine connects to the router. | BrightLine |
| Term | Brightline Hub | BrightLine Hub |  | Warning |  | Open Brightline Hub. | Open BrightLine Hub. | BrightLine Hub |
| Term | meshlink | MeshLink |  | Warning |  | Meshlink connects the devices. | MeshLink connects the devices. | MeshLink |
| Term | firm ware | firmware |  | Error |  | Update the firm ware. | Update the firmware. | firmware (never "firm ware") |
| Term | ethernet | Ethernet |  | Warning |  | Connect the ethernet cable. | Connect the Ethernet cable. | Ethernet |
| Term | ipv6 | IPv6 |  | Warning |  | The router supports ipv6. | The router supports IPv6. | IPv6 |
| Term | qos | QoS |  | Warning |  | Enable qos. | Enable QoS. | QoS |
| Term | lan | LAN |  | Warning |  | Connect to the lan. | Connect to the LAN. | LAN |
| Term | usb-c | USB-C |  | Warning |  | Connect the usb-c cable. | Connect the USB-C cable. | USB-C |
| Word | as you know |  |  | Warning |  | As you know, the router supports IPv6. | The router supports IPv6. | - "as you know" |
| Word | needless to say |  |  | Warning |  | Needless to say, restart the router. | Restart the router. | - "needless to say" |
| Word | in the event that | if |  | Warning |  | In the event that the light is red, restart the router. | If the light is red, restart the router. | - "in the event that" (say "if") |
| Word | at this point in time | now |  | Warning |  | At this point in time, the router is ready. | Now, the router is ready. | - "at this point in time" (say "now") |
| Word | due to the fact that | because |  | Warning |  | The connection failed due to the fact that the cable is loose. | The connection failed because the cable is loose. | - "due to the fact that" (say "because") |
| Word | it should be noted that | (delete) |  | Warning |  | It should be noted that the router is offline. | The router is offline. | - "it should be noted that" (delete) |
| Word | very |  |  | Warning |  | The signal is very strong. | The signal is strong. | - "very" |
| Word | basically |  |  | Warning |  | Basically, the router is ready. | The router is ready. | - "basically" |
| Word | reboot | restart |  | Warning |  | Reboot the router. | Restart the router. | - "reboot" (say "restart") |
| Word | kill | stop |  | Warning |  | Kill the process. | Stop the process. | - "kill" (say "stop") |
| Word | dummy | placeholder |  | Warning |  | Enter a dummy value. | Enter a placeholder value. | - "dummy" (say "placeholder") |
| Word | and/or |  |  | Warning |  | Connect the router and/or the hub. | Connect the router and the hub. | - "and/or" |
| Pattern | etc\. |  |  | Suggestion |  | Connect the router, hub, etc. | Connect the router and hub. | - "etc." - consider listing the items instead |
| Pattern | \s{2,} |  |  | Warning |  | The router  is ready. | The router is ready. | - no double spaces |
| Pattern | version\s\d+\.\d+ | v2.4 |  | Error |  | Install version 2.4. | Install v2.4. | - version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Pattern | V\d+\.\d+ | v2.4 |  | Error |  | Install V2.4. | Install v2.4. | - version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Pattern | ver\.\s\d+\.\d+ | v2.4 |  | Error |  | Install ver. 2.4. | Install v2.4. | - version numbers as vN.N (v2.4, never "version 2.4", "V2.4" or "ver. 2.4") |
| Guideline |  |  | Put IP addresses in code font. | Warning |  | Set the IP address to 192.0.2.1. | Set the IP address to `192.0.2.1`. | - IP addresses in code font |
| Pattern | \d+[A-Za-z]+ |  |  | Warning |  | The speed is 100Mbps. | The speed is 100 Mbps. | - speeds: number, space, unit (100 Mbps, not 100Mbps) |
| Pattern | \d+\s% |  |  | Warning |  | The signal is 50 %. | The signal is 50%. | - no space before a percent sign (50%, not 50 %) |
| Pattern | \d+[ap]m |  |  | Error |  | The router restarts at 5pm. | The router restarts at 17:00. | - times use 24-hour clock HH:MM, never "5pm" |
| Pattern | !! |  |  | Error |  | The router is ready!! | The router is ready! | - no "!!" ever |
| Pattern | :\d+ | port 8080 |  | Warning |  | Connect to :8080. | Connect to port 8080. | - ports written "port 8080", not ":8080" |
```