# Third-party notices

TransitX ships or uses the following third-party software, fonts and services. Photographs are listed separately in [Image credits](IMAGE_CREDITS.md).

| Component | Version | Use | License or terms |
| --- | --- | --- | --- |
| [Bootstrap](https://getbootstrap.com) | 5.3.9 | Base styles, served from `wwwroot/lib/bootstrap` | MIT, see `wwwroot/lib/bootstrap/LICENSE` |
| [Leaflet](https://leafletjs.com) | 1.9.4 | Route maps, served from `wwwroot/lib/leaflet` and checked against its published SHA-256 hash | BSD 2-Clause, see `wwwroot/lib/leaflet/LICENSE` |
| [Readex Pro](https://fonts.google.com/specimen/Readex+Pro) | Variable | Interface font, served from `wwwroot/fonts/readex-pro` | SIL Open Font License 1.1 |
| [OpenStreetMap](https://www.openstreetmap.org/copyright) tiles and data | Service | Map background, loaded by the browser from `tile.openstreetmap.org` | Data under the Open Database License; the map shows the required attribution. Light use under the [tile usage policy](https://operations.osmfoundation.org/policies/tiles/) |
| [OSRM](https://project-osrm.org) demo server | Service | Road distance, duration and line between stops, requested only when stops change: by the server, or by the editor's browser when the server cannot connect. Home pins are never sent | [Demo server usage policy](https://github.com/Project-OSRM/osrm-backend/wiki/Demo-server); results are cached on the route. Set `Routing:OsrmUrl` to a self-hosted OSRM, or leave it empty to use distance estimates |

The demo OSRM server and the public OpenStreetMap tile servers suit development and a semester demonstration. A production deployment should use its own OSRM instance and a tile provider that permits its traffic.
