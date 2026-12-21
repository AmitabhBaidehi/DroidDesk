# TURN (coturn) Setup

`infrastructure/docker/docker-compose.yml` runs `coturn/coturn:latest` with `--lt-cred-mech` on port `3478`.
`DroidDesk.Server.Api` reads `WebRtc:StunUrl`, `WebRtc:TurnUrl`, `WebRtc:TurnUsername`, and `WebRtc:TurnCredential` and returns them to authenticated session participants via `GET /api/v1/sessions/{id}/ice-servers`.
