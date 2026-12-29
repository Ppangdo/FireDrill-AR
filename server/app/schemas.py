"""Server contract (명세서 14.6). Field names match the C# DTOs in FireDrill.Core.Contracts.

Every request/response body carries schema_version = 1 (v2 POST /sessions: 2).

v2 (docs/v2/INTERFACES.md v1.2, stage 0): models for I5, I6, I11, I12 are shapes only.
New fields on existing models are optional so v1 (PC demo) requests and messages are unchanged.
The I3/I4 bundle body is a JSON Schema (contracts/schemas/map_bundle). The I10 models here have the same
shape as contracts/schemas/report_*.schema.json; a test runs the same examples through both.
"""
from __future__ import annotations

from typing import Annotated, Any, Literal, get_args
from uuid import UUID

from pydantic import BaseModel, ConfigDict, Field, model_validator

SchemaVersion = Literal[1]
Outcome = Literal["escaped", "rescued", "failed", "timeout", "aborted"]
Grade = Literal["good", "normal", "poor", "na"]
NpcAction = Literal["evacuate", "follow_player", "freeze", "ask_help", "go_elevator", "hide"]
PlayerAction = Literal["warn", "escort", "ignore", "none"]
Emotion = Literal["calm", "scared", "panicked", "relieved", "stubborn"]
EventType = Literal[
    "RUN_START", "RUN_END", "STATE_CHANGE", "CUE_EXPOSED", "ZONE_ENTER", "POSTURE", "SAMPLE",
    "HANDLE_CHECK", "DOOR_OPEN", "DOOR_CLOSE", "ALARM_PRESSED", "SHOUT", "PICKUP", "USE",
    "TOWEL_WET", "TOWEL_EQUIP", "EXTINGUISH", "ELEVATOR_CALL", "WINDOW_SIGNAL",
    "NPC_INTERACT", "CROWD_FOLLOW", "BODY_STAGE", "ABORT",
]

# ---- v2 shared values (INTERFACES) -------------------------------------------
PressIdPattern = r"^p_"
# I12 / D6: accepted on input, then stored without spaces and leading zeros as "2-3-7".
PARTICIPANT_CODE_INPUT = r"^\s*\d{1,2}\s*-\s*\d{1,2}\s*-\s*\d{1,2}\s*$"
PARTICIPANT_CODE = r"^\d{1,2}-\d{1,2}-\d{1,2}$"
PressReason = Literal["unpaired", "no_active_run", "debounced", "device_offline", "too_old", "ambiguous"]
AckResult = Literal["applied", "ignored", "rejected"]
# I6 ignored reasons (L4). rejected reasons are IntentResult.Reason (I14, L5).
AckIgnoredReason = Literal["not_training", "paused", "other_run", "unknown_target"]
AckRejectedReason = Literal["not_training", "paused", "duplicate", "unknown_target", "wrong_target", "already_done",
                            "no_towel", "hold_too_short", "too_far", "extinguisher_empty"]
Phase = Literal["align", "student", "put_on", "lens_fit", "standing", "door_check", "briefing", "training",
                "abort_confirm", "tracking_hold", "end"]
RunState = Literal["active", "finished", "cancelled", "closed"]
ClosedBy = Literal["stale", "replaced", "staff"]


class Strict(BaseModel):
    model_config = ConfigDict(extra="forbid")


# ---- shared payloads -------------------------------------------------------

class LogEvent(Strict):
    run_id: str
    seq: int = Field(ge=1)
    t: float = Field(ge=0)
    type: EventType
    zone: str | None
    pos: tuple[float, float, float]
    head_ratio: float = Field(ge=0)
    c_head: float = Field(ge=0, le=1)
    fed: float = Field(ge=0)
    zone_d: float = Field(ge=0, le=1)
    layer_y: float
    data: dict[str, Any] = Field(default_factory=dict)


class ItemResult(Strict):
    id: str
    grade: Grade
    points: float = Field(ge=0)
    max: float = Field(ge=0)
    evidence: dict[str, Any] = Field(default_factory=dict)
    rule_ref: str


class TimelinePoint(Strict):
    t: float
    c_head: float
    zone: str | None


class EvaluationResult(Strict):
    schema_version: SchemaVersion = 1
    run_id: str
    outcome: Outcome
    total_pct: int = Field(ge=0, le=100)
    elapsed_s: float = Field(ge=0)
    items: list[ItemResult]
    timeline: list[TimelinePoint]
    weak_zones: list[str] = Field(max_length=2)


class ReportItemText(Strict):
    id: str
    good: str
    improve: str
    guideline: str


class ReportText(Strict):
    summary: str
    items: list[ReportItemText]


class NpcReactRequest(Strict):
    schema_version: SchemaVersion = 1
    npc_id: str
    persona: str
    current_action: NpcAction
    zone: str | None
    player_action: PlayerAction
    smoke_level: int = Field(ge=0, le=3)
    recent_events: list[str] = Field(default_factory=list, max_length=10)


class NpcReaction(Strict):
    action: NpcAction
    line: str = Field(max_length=60)
    emotion: Emotion


# ---- REST bodies -----------------------------------------------------------

class HealthResponse(Strict):
    schema_version: SchemaVersion = 1
    ok: bool
    llm: Literal["claude", "fake", "off"]
    server_time: str


class CreateSessionRequest(Strict):
    schema_version: SchemaVersion = 1
    building_id: str
    participant_code: str = Field(max_length=16)
    device_id: str


class CreateSessionRequestV2(Strict):
    """I12 v2 (phone). device_id must be the token's device."""
    schema_version: Literal[2]
    floor_map_id: str = Field(pattern=r"^fm_")
    floor_map_version: int = Field(ge=1)
    participant_code: str = Field(max_length=16, pattern=PARTICIPANT_CODE_INPUT)
    device_id: str


# POST /sessions accepts both: v1 (building_id, PC demo) and v2 (schema_version 2).
CreateSessionBody = CreateSessionRequestV2 | CreateSessionRequest


class CreateSessionResponse(Strict):
    schema_version: Literal[1, 2] = 1
    session_id: UUID
    participant_code: str | None = Field(default=None, pattern=PARTICIPANT_CODE,
                                         description="v2 only: normalized participant code")


class CreateRunRequest(Strict):
    schema_version: SchemaVersion = 1
    scenario_id: str
    attempt: int = Field(ge=1)


class CreateRunResponse(Strict):
    schema_version: SchemaVersion = 1
    run_id: UUID


class CancelRunRequest(Strict):
    """I12 POST /runs/{rid}/cancel: only before RUN_START, else 409 run_not_cancellable."""
    schema_version: SchemaVersion = 1
    reason: str


class PostEventsRequest(Strict):
    schema_version: SchemaVersion = 1
    events: list[LogEvent] = Field(max_length=500)


class PostEventsResponse(Strict):
    schema_version: SchemaVersion = 1
    accepted: int
    last_seq: int


class FinishRunRequest(Strict):
    schema_version: SchemaVersion = 1
    outcome: Outcome
    evaluation: EvaluationResult


class OkResponse(Strict):
    schema_version: SchemaVersion = 1
    ok: bool = True


class ReportRequest(Strict):
    schema_version: SchemaVersion = 1
    evaluation: EvaluationResult


class ReportResponse(Strict):
    schema_version: SchemaVersion = 1
    report: ReportText
    model: str
    fallback_used: bool
    latency_ms: int


class NpcReactResponse(NpcReaction):
    schema_version: SchemaVersion = 1
    source: Literal["llm", "fallback"]


class ErrorBody(Strict):
    code: Literal["bad_token", "not_found", "invalid", "llm_timeout", "llm_error",
                  # v2 (INTERFACES common rules)
                  "map_busy", "map_invalid", "too_large", "unknown_button", "unknown_target",
                  "run_not_cancellable", "run_not_active"]
    message: str


class ErrorResponse(Strict):
    error: ErrorBody


class MapIssue(Strict):
    """contracts/schemas/map_issue.schema.json (I3). code list: contracts/README.md."""
    path: str
    code: Literal["edge_same_zone", "edge_side_missing", "no_exit", "anchor_near_door",
                  "zone_unreachable", "no_exit_path", "edge_far_from_zones", "zone_overlap", "zone_type_unknown",
                  "door_handle_missing", "baseline_short", "spawn_outside",
                  "bundle_floor_mismatch", "file_missing", "file_unlisted", "schema_invalid"]
    level: Literal["error", "warn"]
    message_ko: str
    target: str | None = Field(pattern=r"^(z_|e_|o_|npc_|c_)")


class MapInvalidResponse(ErrorResponse):
    """422 map_invalid (POST /maps)."""
    issues: list[MapIssue]


class MapBusy(Strict):
    run_id: str
    device_id: str
    participant_code: str
    started_at: str


class MapBusyResponse(ErrorResponse):
    """409 map_busy (POST /sessions/{sid}/runs)."""
    busy: MapBusy


# ---- I3, I4 map API (bundle bodies: contracts/schemas/map_bundle.schema.json) --

class MapValidateResponse(Strict):
    schema_version: SchemaVersion = 1
    ok: bool
    issues: list[MapIssue]


class MapSaveResponse(Strict):
    schema_version: SchemaVersion = 1
    floor_map_id: str = Field(pattern=r"^fm_")
    version: int = Field(ge=1)


class MapListItem(Strict):
    floor_map_id: str = Field(pattern=r"^fm_")
    building_id: str
    name: str
    latest_version: int = Field(ge=1)
    updated_at: str


class MapListResponse(Strict):
    schema_version: SchemaVersion = 1
    server_time: str
    maps: list[MapListItem]


class MapVersionItem(Strict):
    version: int = Field(ge=1)
    created_at: str
    device: str
    scenario_ids: list[str]


class MapVersionsResponse(Strict):
    schema_version: SchemaVersion = 1
    server_time: str
    versions: list[MapVersionItem]


class AuthoringSettings(Strict):
    """Key groups scan.*, editor.*, alignment.*, maps.*. The keys inside a group belong to L1/L2."""
    scan: dict[str, Any]
    editor: dict[str, Any]
    alignment: dict[str, Any]
    maps: dict[str, Any]


class MapAuthoringKitResponse(Strict):
    """GET /maps/authoring-kit (I3)."""
    schema_version: SchemaVersion = 1
    server_time: str
    scenario_template: dict[str, Any]
    settings: AuthoringSettings


class MapButtonPair(Strict):
    button_id: str = Field(pattern=r"^btn_[a-z0-9_]+$")
    target_id: str = Field(pattern=r"^(o_|e_)")
    label: str = Field(min_length=1, max_length=20)
    updated_at: str


class MapButtonsResponse(Strict):
    """GET /maps/{fm}/buttons (I4, I11; fields: L2 5.1)."""
    schema_version: SchemaVersion = 1
    server_time: str
    buttons: list[MapButtonPair]


# ---- I5 buttons (bodies also in contracts/schemas/button_*.schema.json) --------

class ButtonPressRequest(Strict):
    schema_version: SchemaVersion = 1
    boot: int = Field(ge=1)
    seq: int = Field(ge=1)
    held_ms: int = Field(ge=0)
    age_ms: int | None = Field(default=None, ge=0)
    prev_rtt_ms: int | None = Field(default=None, ge=0)
    battery_pct: int | None = Field(ge=0, le=100)
    fw: str = Field(max_length=32)


def _check_press_reason(routed: bool, reason: str | None) -> None:
    if routed == (reason is not None):
        raise ValueError("reason is set exactly when routed is false")


class ButtonPressResponse(Strict):
    """Send with exclude_none: the JSON Schema has no reason field when routed is true."""
    schema_version: SchemaVersion = 1
    accepted: Literal[True] = True  # always true on 2xx; routed tells whether it went to the phone
    routed: bool
    press_id: str = Field(pattern=PressIdPattern)
    reason: PressReason | None = Field(default=None, description="only when routed is false")

    @model_validator(mode="after")
    def _reason_iff_not_routed(self):
        _check_press_reason(self.routed, self.reason)
        return self


class ButtonHeartbeatRequest(Strict):
    schema_version: SchemaVersion = 1
    boot: int = Field(ge=1)
    uptime_s: int = Field(ge=0)
    battery_pct: int | None = Field(ge=0, le=100)
    rssi: int | None
    fw: str = Field(max_length=32)


class ButtonHeartbeatResponse(Strict):
    schema_version: SchemaVersion = 1
    ok: bool
    heartbeat_s: float = Field(gt=0)
    stay_awake: bool


# ---- I11 staff commands (shapes INTERFACES fixes) ------------------------------

class StaffPressRequest(Strict):
    """POST /staff/press: a stand-in press, routed like I5 with source staff and held_s null."""
    schema_version: SchemaVersion = 1
    floor_map_id: str = Field(pattern=r"^fm_")
    target_id: str = Field(pattern=r"^(o_|e_)")


class StaffPressResponse(Strict):
    """Send with exclude_none, like ButtonPressResponse."""
    schema_version: SchemaVersion = 1
    server_time: str
    routed: bool
    press_id: str = Field(pattern=PressIdPattern)
    reason: PressReason | None = None

    @model_validator(mode="after")
    def _reason_iff_not_routed(self):
        _check_press_reason(self.routed, self.reason)
        return self


class ButtonPairRequest(Strict):
    """PUT /maps/{fm}/buttons/{button_id}"""
    schema_version: SchemaVersion = 1
    target_id: str = Field(pattern=r"^(o_|e_)")
    label: str = Field(min_length=1, max_length=20)


class PressAck(Strict):
    """The I6 ack as received."""
    result: AckResult
    reason: str | None
    t: float | None


class PressRecord(Strict):
    """I11 press: /staff/runs/active presses[], /staff/buttons last_press, I10 button_log.
    state is decided by the server; screens do not recompute it."""
    press_id: str = Field(pattern=PressIdPattern)
    source: Literal["button", "staff"]
    button_id: str | None = Field(pattern=r"^btn_[a-z0-9_]+$")
    target_id: str | None = Field(pattern=r"^(o_|e_)")  # null: unpaired button
    received_at: str
    routed: bool
    reason: PressReason | None
    ack: PressAck | None
    ack_received_at: str | None
    state: Literal["none", "pending", "timeout", "applied", "ignored", "rejected"]


class ActiveRun(Strict):
    run_id: str
    session_id: str
    participant_code: str
    device_id: str
    device_connected: bool
    phase: Phase | None
    floor_map_version: int = Field(ge=1)
    scenario_id: str
    attempt: int = Field(ge=1)
    started_at: str
    last_activity_age_s: float = Field(ge=0)


class StaffMapRow(Strict):
    """One map. presses belong to the map, not the run: presses without a run must show too."""
    floor_map_id: str = Field(pattern=r"^fm_")
    name: str
    latest_version: int = Field(ge=1)
    active_run: ActiveRun | None
    presses: list[PressRecord]


class StaffActiveRunsResponse(Strict):
    """GET /staff/runs/active: one row per map, maps without a run included."""
    schema_version: SchemaVersion = 1
    server_time: str
    maps: list[StaffMapRow]


class StaffButtonPair(Strict):
    floor_map_id: str = Field(pattern=r"^fm_")
    target_id: str = Field(pattern=r"^(o_|e_)")
    label: str = Field(min_length=1, max_length=20)
    in_latest_version: bool


class StaffButton(Strict):
    button_id: str = Field(pattern=r"^btn_[a-z0-9_]+$")
    pairs: list[StaffButtonPair]
    last_seen_at: str | None
    boot: int | None = Field(ge=1)
    uptime_s: int | None = Field(ge=0)
    battery_pct: int | None = Field(ge=0, le=100)
    rssi: int | None
    fw: str | None
    last_press: PressRecord | None


class StaffButtonsResponse(Strict):
    """GET /staff/buttons: buttons that never sent anything are included."""
    schema_version: SchemaVersion = 1
    server_time: str
    buttons: list[StaffButton]


class UiConfigButtons(Strict):
    ack_timeout_s: float = Field(gt=0)


class StaffUiConfigResponse(Strict):
    """GET /staff/ui-config. The keys inside web (web.*) are L6's."""
    schema_version: SchemaVersion = 1
    server_time: str
    web: dict[str, Any]
    buttons: UiConfigButtons


# ---- I10 reports (same shapes as contracts/schemas/report_*.schema.json) ------

ServerCheckStatus = Literal["match", "mismatch", "missing_events", "error", "pending"]


class ReportListItem(Strict):
    run_id: str = Field(min_length=1)
    participant_code: str = Field(max_length=16)
    floor_map_id: str | None = Field(pattern=r"^fm_")  # null: v1 (PC demo) run
    floor_map_version: int | None = Field(ge=1)
    scenario_id: str
    attempt: int = Field(ge=1)
    started_at: str = Field(min_length=1)
    ended_at: str | None
    outcome: Outcome | None
    total_pct: int | None = Field(ge=0, le=100)
    grades: dict[str, Grade] | None
    staff_input_count: int = Field(ge=0)
    server_check_status: ServerCheckStatus | None
    closed_by: ClosedBy | None


class ReportListResponse(Strict):
    """GET /reports. Not paged; cancelled runs are not listed."""
    schema_version: SchemaVersion = 1
    server_time: str = Field(min_length=1)
    reports: list[ReportListItem]


class ReportAbort(Strict):
    by: Literal["trainee", "staff", "system"]
    reason: Literal["trainee_request", "staff_request", "network", "tracking_lost"] | None


class ReportRun(Strict):
    run_id: str = Field(min_length=1)
    session_id: str = Field(min_length=1)
    participant_code: str = Field(max_length=16)
    device_id: str = Field(min_length=1)
    floor_map_id: str | None = Field(pattern=r"^fm_")
    floor_map_version: int | None = Field(ge=1)
    scenario_id: str
    attempt: int = Field(ge=1)
    started_at: str = Field(min_length=1)
    ended_at: str | None
    state: Literal["active", "finished", "closed"]  # cancelled runs give 404
    outcome: Outcome | None
    abort: ReportAbort | None
    closed_by: ClosedBy | None


class ReportItemMeta(Strict):
    id: str
    name: str
    weight: float = Field(ge=0)
    mvp: bool
    rule_ref: str
    guideline: str


class ReportDetailText(ReportText):
    model: str
    fallback_used: bool


class ReportStaffInput(Strict):
    t: float = Field(ge=0)
    type: str
    target_id: str | None = Field(pattern=r"^(o_|e_)")
    press_id: str = Field(pattern=PressIdPattern)


class ReportButtonLogItem(PressRecord):
    latency_ms: float | None = Field(ge=0)


class ServerCheckDiff(Strict):
    item: str
    phone: Any
    server: Any


class ServerCheck(BaseModel):
    """Open, like the JSON Schema: L2 may add its own detail fields."""
    model_config = ConfigDict(extra="allow")
    status: ServerCheckStatus
    diff: list[ServerCheckDiff]


class ReportDetailResponse(Strict):
    """GET /reports/{run_id}."""
    schema_version: SchemaVersion = 1
    server_time: str = Field(min_length=1)
    run: ReportRun
    evaluation: EvaluationResult | None
    items_meta: list[ReportItemMeta]
    report_text: ReportDetailText | None
    path: list[tuple[float, float, float, str | None]]
    staff_inputs: list[ReportStaffInput]
    button_log: list[ReportButtonLogItem]
    server_check: ServerCheck | None


class ReportOutcomes(Strict):
    escaped: int = Field(ge=0)
    rescued: int = Field(ge=0)
    failed: int = Field(ge=0)
    timeout: int = Field(ge=0)
    aborted: int = Field(ge=0)


class ReportTotalPct(Strict):
    avg: float | None
    min: float | None
    max: float | None


class ReportSummaryItem(Strict):
    id: str
    graded_n: int = Field(ge=0)
    na_n: int = Field(ge=0)
    avg_ratio: float | None = Field(ge=0, le=1)
    good_n: int = Field(ge=0)
    normal_n: int = Field(ge=0)
    poor_n: int = Field(ge=0)


class ReportSummaryResponse(Strict):
    """GET /reports/summary."""
    schema_version: SchemaVersion = 1
    server_time: str = Field(min_length=1)
    basis: Literal["latest", "all"]
    student_count: int = Field(ge=0)
    run_count: int = Field(ge=0)
    floor_map_ids: list[str]
    outcomes: ReportOutcomes
    total_pct: ReportTotalPct
    items_meta: list[ReportItemMeta]
    items: list[ReportSummaryItem]
    most_missed: list[str]


class StaffDevice(Strict):
    device_id: str
    kind: Literal["phone", "web", "smoke"]  # DEVICE_TOKENS entry ending in ":web" / ":smoke", else phone
    connected: bool
    status: WsStatus | None  # phase (I12) is inside status
    status_age_s: float | None


class StaffDevicesResponse(Strict):
    """GET /staff/devices, v2 shape. Shape only: the route keeps its v1 body until L2 implements it."""
    schema_version: SchemaVersion = 1
    server_time: str
    devices: list[StaffDevice]


class CloseRunResponse(Strict):
    """POST /staff/runs/{rid}/close. 404 not_found, 409 run_not_active."""
    schema_version: SchemaVersion = 1
    ok: bool
    run_id: str
    closed_by: ClosedBy


# ---- WebSocket /ws/device/{device_id}?token=... ----------------------------

class WsStatus(Strict):
    type: Literal["status"] = "status"
    run_id: str | None
    state: str
    t: float
    zone: str | None
    fed: float
    stage: int = Field(ge=0, le=4)
    phase: Phase | None = Field(default=None, description="v2 (I12), optional")


class WsAbort(Strict):
    type: Literal["abort"] = "abort"
    by: Literal["staff", "system"]
    reason: Literal["staff_request", "network"] | None = Field(default=None, description="v2 (I12), optional")


class WsObjectUsed(Strict):
    """I6 server -> phone. held_s: held_ms / 1000 for a button, null for staff (hold already satisfied)."""
    type: Literal["object_used"] = "object_used"
    run_id: str
    press_id: str = Field(pattern=PressIdPattern)
    target_id: str = Field(pattern=r"^(o_|e_)")
    source: Literal["button", "staff"]
    held_s: float | None = Field(ge=0)
    server_time: str


class WsObjectUsedAck(Strict):
    """I6 phone -> server, sent after the engine handled the intent (I14 IntentHandled).
    applied: no reason. ignored: AckIgnoredReason (L4). rejected: AckRejectedReason (L5)."""
    type: Literal["object_used_ack"] = "object_used_ack"
    press_id: str = Field(pattern=PressIdPattern)
    result: AckResult
    reason: str | None = None
    t: float | None = Field(description="run time it was handled at; null outside a run")

    @model_validator(mode="after")
    def _reason_matches_result(self):
        allowed = {"applied": (None,), "ignored": get_args(AckIgnoredReason),
                   "rejected": get_args(AckRejectedReason)}[self.result]
        if self.reason not in allowed:
            raise ValueError(f"reason {self.reason!r} is not allowed for result {self.result!r}")
        return self


# I15 smoke values. The smoke calculator (server PC) connects to /ws/smoke/{device_id}?token=... with a ":smoke" token;
# the server passes messages between it and the phone's /ws/device/ socket. Shapes only until L2 implements the relay.

ZoneIdKey = Annotated[str, Field(pattern=r"^z_")]
EdgeIdKey = Annotated[str, Field(pattern=r"^e_")]
SmokeNotReadyReason = Literal["no_calculator", "preparing", "busy", "map_failed"]


class WsSmokePrepare(Strict):
    """server -> calculator. The calculator downloads the map itself (I4)."""
    type: Literal["smoke_prepare"] = "smoke_prepare"
    run_id: str
    floor_map_id: str = Field(pattern=r"^fm_")
    floor_map_version: int = Field(ge=1)
    scenario_id: str = Field(pattern=r"^s_")
    state_interval_s: float = Field(gt=0)
    input_timeout_s: float = Field(gt=0)


class WsSmokeStop(Strict):
    """server -> calculator: the run finished, was cancelled or was closed."""
    type: Literal["smoke_stop"] = "smoke_stop"
    run_id: str


class WsSmokeReady(Strict):
    """calculator -> server -> phone. The server itself sends no_calculator."""
    type: Literal["smoke_ready"] = "smoke_ready"
    run_id: str
    ready: bool
    reason: SmokeNotReadyReason | None

    @model_validator(mode="after")
    def _reason_only_when_not_ready(self):
        if self.ready == (self.reason is not None):
            raise ValueError("reason is required when ready is false and must be null when it is true")
        return self


class SmokeZone(Strict):
    d: float = Field(ge=0, le=1, description="smoke density, log zone_d")
    layer_y: float = Field(ge=0, allow_inf_nan=False, description="bottom of the smoke layer above the floor (m); no smoke: ceiling height")
    temp_c: float = Field(allow_inf_nan=False)


class WsSmokeState(Strict):
    """calculator -> server -> phone, every state_interval_s after ignition. zones holds every zone of the map."""
    type: Literal["smoke_state"] = "smoke_state"
    run_id: str
    fire_t: float = Field(ge=0, allow_inf_nan=False, description="seconds since ignition these values belong to")
    zones: dict[ZoneIdKey, SmokeZone] = Field(min_length=1)


class WsFireInput(Strict):
    """phone -> server -> calculator: the whole state, sent at once on a change and every smoke.input_interval_s."""
    type: Literal["fire_input"] = "fire_input"
    run_id: str
    fire_t: float | None = Field(ge=0, allow_inf_nan=False, description="seconds since ignition without pauses; null before it")
    running: bool
    doors: dict[EdgeIdKey, bool] = Field(description="every door of the map: open in the engine?")
    extinguished: bool

    @model_validator(mode="after")
    def _nothing_runs_before_ignition(self):
        if self.fire_t is None and (self.running or self.extinguished):
            raise ValueError("running and extinguished must be false before ignition")
        return self


class WsPing(Strict):
    type: Literal["ping"] = "ping"
