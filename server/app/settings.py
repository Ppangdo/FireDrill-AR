"""Server settings (명세서 9장). Values come from environment variables or server/.env.

Every number the server uses lives here, not in code.
"""
from __future__ import annotations

import hmac
from functools import cached_property
from pathlib import Path
from typing import Literal

from pydantic import Field
from pydantic_settings import BaseSettings, SettingsConfigDict

SERVER_DIR = Path(__file__).resolve().parents[1]
REPO_DIR = SERVER_DIR.parent
CONFIG_DIR = REPO_DIR / "unity" / "Assets" / "FireDrill" / "Config"


CANCEL_REASON_MAX = 32
# Bound socket backpressure independently of the phone acknowledgement deadline.
BUTTON_SEND_TIMEOUT_S = 0.25


class Settings(BaseSettings):
    model_config = SettingsConfigDict(
        env_file=SERVER_DIR / ".env", env_file_encoding="utf-8", extra="ignore",
    )

    anthropic_api_key: str = ""
    llm_mode: Literal["claude", "fake", "off"] = "fake"
    # "device:token,device:token". A token authorises REST calls; the WebSocket also
    # checks that the token belongs to the device in the path.
    device_tokens: str = "pc-01:dev-token-change-me"
    # Relative sqlite paths resolve against server/, not the current directory.
    database_url: str = "sqlite:///./firedrill.db"

    npc_model: str = "claude-haiku-5-5"
    npc_effort: Literal["low", "medium", "high"] = "low"
    npc_max_tokens: int = 2048
    npc_timeout_s: float = 3.0

    report_model: str = "claude-sonnet-5-5"
    report_effort: Literal["low", "medium", "high"] = "medium"
    report_max_tokens: int = 8000
    report_timeout_s: float = 10.0

    reports_path_max_points: int = Field(2000, ge=2)
    reports_missing_seq_limit: int = Field(10000, gt=0)
    runs_stale_s: float = Field(default=60, gt=0, allow_inf_nan=False)
    runs_reap_interval_s: float = Field(default=5, gt=0, allow_inf_nan=False)
    runs_activity_flush_s: float = Field(default=10, gt=0, allow_inf_nan=False)

    smoke_state_interval_s: float = Field(default=0.5, gt=0, allow_inf_nan=False)
    smoke_input_timeout_s: float = Field(default=3.0, gt=0, allow_inf_nan=False)

    button_tokens: str = ""
    buttons_debounce_s: float = Field(1, ge=0)
    buttons_heartbeat_s: float = Field(30, gt=0)
    buttons_max_latency_ms: int = Field(500, gt=0)
    buttons_max_press_age_ms: int = Field(3000, ge=0)
    buttons_ack_timeout_s: float = Field(2, gt=0)
    buttons_stay_awake_always: bool = False
    latency_samples: int = Field(20, gt=0)
    web_staff_poll_s: float = 1
    web_maps_poll_s: float = 10
    web_request_timeout_s: float = 3
    web_status_stale_s: float = 5
    web_fed_mid: float = 0.3
    web_fed_high: float = 0.6
    web_button_silent_s: float | None = None
    web_battery_low_pct: int = 20
    web_just_pressed_s: float = 5
    web_confirm_window_s: float = 3
    web_recent_presses_n: int = Field(10, ge=1)
    web_reports_default_days: int = 30
    web_missed_top_n: int = 3
    web_path_gap_s: float = 3
    web_replay_speed: float = 4
    web_map_margin_m: float = 1
    web_large_scale: float = 1.5

    @property
    def web(self):
        values = {k[4:]: getattr(self, k) for k in type(self).model_fields if k.startswith("web_")}
        if values["button_silent_s"] is None:
            values["button_silent_s"] = 3 * self.buttons_heartbeat_s
        return values

    ws_ping_interval_s: float = 2.0

    config_dir: Path = CONFIG_DIR
    prompts_dir: Path = SERVER_DIR / "prompts"
    static_dir: Path = SERVER_DIR / "app" / "static"

    contracts_tools_dir: Path = REPO_DIR / "contracts" / "tools"
    maps_dir: Path = SERVER_DIR / "data" / "maps"
    maps_scenario_template_path: Path | None = None
    maps_edge_zone_snap_m: float = 0.30
    maps_zone_overlap_m2: float = 0.01
    maps_max_bundle_bytes: int = 5 * 1024 * 1024
    maps_max_file_bytes: int = 5 * 1024 * 1024
    maps_max_files: int = 10
    maps_max_scan_bytes: int = 50 * 1024 * 1024
    maps_multipart_overhead_bytes: int = 64 * 1024
    scan: dict = dict(min_confidence="medium", corner_merge_m=0.10, door_merge_m=0.30,
                      door_merge_deg=15, zone_probe_m=0.30, zone_gap_m=0.30, guide_corridor_segment_m=10)
    editor: dict = dict(anchor_level_tol_m=0.03, corner_angle_min_deg=60, corner_angle_max_deg=120,
                        default_ceiling_h_m=2.4, default_door_h_m=2.1, handle_height_m=0.95, handle_inset_m=0.07,
                        corridor_split_len_m=8, exit_zone_depth_m=1.5, snap_m=0.15, coord_decimals=4, validate_debounce_ms=600,
                        # 확인 전: 수동 도면의 기물 중심 높이와 이동 가능 여부
                        object_default_y_m=dict(towel=0.8, extinguisher=0.4, phone=0.8, document=0.75,
                                                bag=0.5, alarm=1.4, faucet=0.9, elevator_button=1.1, window=1.5),
                        object_movable=dict(towel=True, extinguisher=False, phone=True, document=True,
                                            bag=True, alarm=False, faucet=False, elevator_button=False, window=False))

    @cached_property
    def alignment(self):
        import json
        import logging

        data = json.loads((self.config_dir / "mobile_runtime.json").read_text(encoding="utf8"))["alignment"]
        if "min_baseline_m" not in data:
            raise ValueError("missing alignment.min_baseline_m")
        if "min_anchor_to_door_m" not in data:
            if self.config_dir != CONFIG_DIR:
                raise ValueError("missing alignment.min_anchor_to_door_m")
            # Compatibility for the bundled mobile config until L4 adds the key (L1 §5.6).
            logging.warning("missing alignment.min_anchor_to_door_m, using L1 default")
            data["min_anchor_to_door_m"] = 1.0
        return data

    @cached_property
    def tokens(self) -> dict[str, str]:
        """token -> device_id"""
        out: dict[str, str] = {}
        for pair in self.device_tokens.split(","):
            pair = pair.strip()
            if not pair:
                continue
            device, sep, token = pair.partition(":")
            token = token.removesuffix(":smoke") if token.endswith(":smoke") else token.removesuffix(":web")
            if not sep or not device.strip() or not token.strip():
                raise ValueError("invalid DEVICE_TOKENS entry")
            out[token.strip()] = device.strip()
        return out

    @cached_property
    def smoke_tokens(self):
        return {p.partition(":")[2].strip().removesuffix(":smoke").strip()
                for p in self.device_tokens.split(",") if p.partition(":")[2].strip().endswith(":smoke")}

    def websocket_allowed(self, device, token, *, smoke=False):
        return bool(token) and any(
            hmac.compare_digest(token.encode(), key.encode())
            for key, owner in self.tokens.items() if owner == device and (key in self.smoke_tokens) == smoke
        )

    @cached_property
    def smoke_devices(self):
        return {p.partition(":")[0].strip() for p in self.device_tokens.split(",")
                if p.partition(":")[2].strip().endswith(":smoke")}

    @cached_property
    def web_devices(self):
        return {p.partition(":")[0].strip() for p in self.device_tokens.split(",")
                if p.partition(":")[2].strip().endswith(":web")}

    @cached_property
    def buttons(self):
        import re

        result = {}
        used = set(self.tokens)
        for entry in self.button_tokens.split(","):
            if not entry.strip():
                continue
            key, _, value = entry.strip().partition(":")
            key, value = key.strip(), value.strip()
            if (not re.fullmatch(r"btn_[a-z0-9_]+", key) or not value
                    or key in result or value in used):
                raise ValueError("invalid or reused BUTTON_TOKENS entry")
            result[key] = value
            used.add(value)
        return result

    @property
    def effective_llm_mode(self) -> Literal["claude", "fake", "off"]:
        """claude without a key behaves as off (fallback responses only)."""
        if self.llm_mode == "claude" and not self.anthropic_api_key:
            return "off"
        return self.llm_mode

    @property
    def resolved_database_url(self) -> str:
        prefix = "sqlite:///"
        url = self.database_url
        if url.startswith(prefix) and not url.startswith(prefix + "/") and url != "sqlite://":
            rel = url[len(prefix):]
            if rel and rel != ":memory:" and not Path(rel).is_absolute():
                return prefix + (SERVER_DIR / rel).resolve().as_posix()
        return url
