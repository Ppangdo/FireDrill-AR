# FireDrill-AR L2 / L3 IoT Button

This branch adds the L2 server endpoints and an ESP32-C3 L3 firmware starter.

## L2 server configuration

Add these values to `server/.env`:

```env
BUTTON_TOKENS=button-01:replace-with-long-random-token
BUTTON_DEBOUNCE_S=1.0
BUTTON_HEARTBEAT_S=30
BUTTON_MAX_PRESS_AGE_MS=3000
BUTTON_ACK_TIMEOUT_S=2.0
BUTTON_MAX_LATENCY_MS=500
```

The server accepts button authentication only through `X-Button-Token`. Staff routes continue to use `X-Device-Token`.

## Register a button

```http
PUT /maps/demo_3f/buttons/button-01
X-Device-Token: <staff-token>
Content-Type: application/json

{"building_id":"demo_3f","object_id":"o_alarm_3f","device_id":"pc-01"}
```

The button press is relayed to the assigned device as a WebSocket `object_used` message. The client must respond with `object_used_ack` containing the same `ack_id` after its interaction engine has accepted or rejected the object action. The HTTP press request waits up to BUTTON_ACK_TIMEOUT_S for that acknowledgement.

## L3 firmware

1. Install ESP32 board support and **ArduinoJson 7** (the sketch uses the `JsonDocument` API).
2. Copy `secrets.example.h` to `secrets.h` and fill in Wi-Fi, server URL, button ID and token.
3. Select an ESP32-C3 board and compile `FireDrillButton.ino`.
4. Connect a normally-open momentary switch between GPIO 4 and GND (change `BUTTON_PIN` to a safe, non-strapping GPIO for your exact board).
5. Ensure the server is reachable from the Wi-Fi network.

The firmware sends heartbeat and press messages over HTTP. It uses a per-boot identifier and monotonically increasing sequence number. A physical board test is still required.

## Endpoints

- `POST /iot/buttons/{button_id}/heartbeat`
- `POST /iot/buttons/{button_id}/press`
- `GET /staff/buttons`
- `PUT /maps/{map_id}/buttons/{button_id}`
- `DELETE /maps/{map_id}/buttons/{button_id}`
- `GET /staff/ui-config`
