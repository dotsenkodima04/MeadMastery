# Changelog

## 1.0.1

- Dedicated servers: fixed the "custom model not applied" warnings at start. A server has no graphics, so the mod fell back to the vanilla fermenter shape for its stations and bases; a station owned by the server could then drop its drinks at the wrong spot and play the wrong effects. The server now sets up the same collider, output point and effects as the clients and skips everything that is only drawn.
- Only servers need this update. Players on 1.0.0 can join a 1.0.1 server.

## 1.0.0

- First public version, for Valheim 1.0.
- Star quality 1–5★ for meads with a per-bottle roll.
- Fermenting skill.
- Two stations, the evaporator and the bottling cask, with their own models, roof check and real smoke.
- Thickening and dilution bases with their own models and icons.
- Optional ValheimCuisine support: its meads and Dvergr potions roll stars, its other potions gain stars through the stations.
- Meads used as recipe ingredients are counted across star levels, lowest stars first.
- Languages: English, Ukrainian, Russian, Polish.
