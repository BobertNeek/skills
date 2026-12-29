from __future__ import annotations

import argparse
import json
import socket
import time
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET
from concurrent.futures import ThreadPoolExecutor
from typing import Any


SSDP_ADDRESS = ("239.255.255.250", 1900)
SSDP_REQUEST = (
    "M-SEARCH * HTTP/1.1\r\n"
    "HOST: 239.255.255.250:1900\r\n"
    'MAN: "ssdp:discover"\r\n'
    "MX: 2\r\n"
    "ST: roku:ecp\r\n\r\n"
).encode("ascii")

KNOWN_APPS = {
    "youtube": "837",
    "netflix": "12",
    "prime video": "13",
    "amazon prime video": "13",
    "hulu": "2285",
    "disney plus": "291097",
    "disney+": "291097",
    "max": "61322",
    "roku channel": "151908",
}

KEY_NAMES = {
    "back": "Back",
    "backspace": "Backspace",
    "down": "Down",
    "enter": "Enter",
    "forward": "Fwd",
    "fwd": "Fwd",
    "home": "Home",
    "info": "Info",
    "instantreplay": "InstantReplay",
    "left": "Left",
    "mute": "VolumeMute",
    "ok": "Select",
    "pause": "Play",
    "play": "Play",
    "power": "Power",
    "poweroff": "PowerOff",
    "poweron": "PowerOn",
    "replay": "InstantReplay",
    "reverse": "Rev",
    "rev": "Rev",
    "right": "Right",
    "search": "Search",
    "select": "Select",
    "up": "Up",
    "volumedown": "VolumeDown",
    "volumemute": "VolumeMute",
    "volumeup": "VolumeUp",
}


def _http_request(url: str, *, method: str = "GET", timeout: float = 4.0) -> dict[str, Any]:
    request = urllib.request.Request(url, method=method)
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            return {
                "ok": 200 <= response.status < 300,
                "status_code": response.status,
                "text": response.read().decode("utf-8", errors="replace"),
            }
    except urllib.error.HTTPError as error:
        return {
            "ok": False,
            "status_code": error.code,
            "text": error.read().decode("utf-8", errors="replace"),
        }
    except (urllib.error.URLError, TimeoutError, OSError) as error:
        return {"ok": False, "status_code": 0, "text": "", "error": str(error)}


def _base_url(device: str) -> str:
    value = device.strip().rstrip("/")
    if not value.startswith(("http://", "https://")):
        value = f"http://{value}"
    parsed = urllib.parse.urlsplit(value)
    host = parsed.hostname or ""
    port = parsed.port or 8060
    return f"http://{host}:{port}"


def _xml_text(root: ET.Element, tag: str) -> str:
    node = root.find(tag)
    return (node.text or "").strip() if node is not None else ""


def _headers(payload: bytes) -> dict[str, str]:
    lines = payload.decode("utf-8", errors="replace").splitlines()[1:]
    result: dict[str, str] = {}
    for line in lines:
        if ":" in line:
            name, value = line.split(":", 1)
            result[name.strip().lower()] = value.strip()
    return result


def _local_ipv4_interfaces() -> list[str]:
    addresses = socket.getaddrinfo(socket.gethostname(), 0, socket.AF_INET, socket.SOCK_DGRAM)
    return sorted({str(item[4][0]) for item in addresses if item[4][0] != "127.0.0.1"})


def discover(*, timeout: float = 4.0) -> list[dict[str, Any]]:
    responses: dict[str, dict[str, str]] = {}
    for local_ip in _local_ipv4_interfaces():
        sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM, socket.IPPROTO_UDP)
        try:
            sock.settimeout(min(timeout, 0.25))
            sock.bind((local_ip, 0))
            sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_IF, socket.inet_aton(local_ip))
            sock.sendto(SSDP_REQUEST, SSDP_ADDRESS)
            deadline = time.monotonic() + timeout
            while time.monotonic() < deadline:
                try:
                    payload, _address = sock.recvfrom(65535)
                except socket.timeout:
                    break
                headers = _headers(payload)
                location = headers.get("location", "")
                if location:
                    responses[location] = headers
        except OSError:
            continue
        finally:
            sock.close()

    candidates: list[str] = []
    for local_ip in _local_ipv4_interfaces():
        octets = local_ip.split(".")
        if len(octets) == 4 and not local_ip.startswith("169.254."):
            prefix = ".".join(octets[:3])
            candidates.extend(f"{prefix}.{host}" for host in range(1, 255) if host != int(octets[3]))

    def probe(ip: str) -> tuple[str, dict[str, Any]]:
        url = f"http://{ip}:8060/query/device-info"
        return ip, _http_request(url, timeout=min(timeout, 0.2))

    with ThreadPoolExecutor(max_workers=64) as executor:
        for ip, response in executor.map(probe, sorted(set(candidates))):
            if response.get("ok"):
                location = f"http://{ip}:8060/"
                responses.setdefault(location, {"location": location, "server": "", "usn": ""})

    devices: list[dict[str, Any]] = []
    for location, headers in responses.items():
        parsed = urllib.parse.urlsplit(location)
        base_url = f"http://{parsed.hostname}:{parsed.port or 8060}"
        info = _http_request(f"{base_url}/query/device-info", timeout=timeout)
        if not info.get("ok"):
            continue
        try:
            root = ET.fromstring(info["text"])
        except ET.ParseError:
            continue
        devices.append(
            {
                "base_url": base_url,
                "ecp_setting_mode": _xml_text(root, "ecp-setting-mode"),
                "friendly_name": _xml_text(root, "friendly-device-name") or _xml_text(root, "user-device-name"),
                "ip": parsed.hostname or "",
                "location": location,
                "model": _xml_text(root, "model-name"),
                "port": parsed.port or 8060,
                "server": headers.get("server", ""),
                "usn": headers.get("usn", ""),
            }
        )
    return sorted(devices, key=lambda item: (item["friendly_name"].lower(), item["ip"]))


def resolve_device(reference: str, devices: list[dict[str, Any]]) -> dict[str, Any]:
    wanted = reference.strip().casefold()
    for device in devices:
        if wanted in {
            str(device.get("friendly_name", "")).casefold(),
            str(device.get("ip", "")).casefold(),
            str(device.get("base_url", "")).casefold(),
        }:
            return device
    raise ValueError(f"Roku device not found: {reference}")


def _blocked(operation: str, device: str, *, key: str = "", app_id: str = "") -> dict[str, Any]:
    result: dict[str, Any] = {
        "backend": "roku",
        "device": device,
        "error": (
            "Roku blocked network control. On the Roku, enable Settings > System > Advanced system "
            "settings > Control by mobile apps > Network access."
        ),
        "http_status": 403,
        "operation": operation,
        "status": "error",
    }
    if key:
        result["key"] = key
    if app_id:
        result["app_id"] = app_id
    return result


def keypress(device: str, key: str, *, dry_run: bool = False, timeout: float = 4.0) -> dict[str, Any]:
    base_url = _base_url(device)
    canonical = KEY_NAMES.get(key.replace("_", "").replace("-", "").casefold(), key)
    url = f"{base_url}/keypress/{urllib.parse.quote(canonical, safe='')}"
    if dry_run:
        return {
            "backend": "roku", "device": base_url, "http_method": "POST", "key": canonical,
            "operation": "keypress", "status": "planned", "url": url,
        }
    response = _http_request(url, method="POST", timeout=timeout)
    if response.get("status_code") == 403:
        return _blocked("keypress", base_url, key=canonical)
    return {
        "backend": "roku", "device": base_url, "http_status": response.get("status_code", 0),
        "key": canonical, "operation": "keypress", "status": "ok" if response.get("ok") else "error",
        **({"error": response.get("error", "Roku request failed")} if not response.get("ok") else {}),
    }


def active(device: str, *, timeout: float = 4.0) -> dict[str, Any]:
    base_url = _base_url(device)
    response = _http_request(f"{base_url}/query/active-app", timeout=timeout)
    result: dict[str, Any] = {
        "backend": "roku", "device": base_url, "http_status": response.get("status_code", 0),
        "status": "ok" if response.get("ok") else "error",
    }
    if not response.get("ok"):
        result["error"] = response.get("error", "Roku request failed")
        return result
    root = ET.fromstring(response["text"])
    app_node = root.find("app")
    if app_node is None:
        result["app"] = None
    else:
        result["app"] = {
            "id": app_node.attrib.get("id", ""), "name": (app_node.text or "").strip(),
            "type": app_node.attrib.get("type", ""), "version": app_node.attrib.get("version", ""),
        }
    return result


def launch(device: str, *, app: str = "", app_id: str = "", dry_run: bool = False, timeout: float = 4.0) -> dict[str, Any]:
    base_url = _base_url(device)
    selected_id = app_id.strip() or KNOWN_APPS.get(app.strip().casefold(), "")
    if not selected_id:
        raise ValueError(f"Unknown Roku app: {app}. Supply --app-id.")
    url = f"{base_url}/launch/{urllib.parse.quote(selected_id, safe='')}"
    if dry_run:
        return {
            "app_id": selected_id, "backend": "roku", "device": base_url, "http_method": "POST",
            "operation": "launch", "status": "planned", "url": url,
        }
    response = _http_request(url, method="POST", timeout=timeout)
    if response.get("status_code") == 403:
        return _blocked("launch", base_url, app_id=selected_id)
    return {
        "app_id": selected_id, "backend": "roku", "device": base_url,
        "http_status": response.get("status_code", 0), "operation": "launch",
        "status": "ok" if response.get("ok") else "error",
        **({"error": response.get("error", "Roku request failed")} if not response.get("ok") else {}),
    }


def device_info(device: str, *, timeout: float = 4.0) -> dict[str, Any]:
    base_url = _base_url(device)
    response = _http_request(f"{base_url}/query/device-info", timeout=timeout)
    if not response.get("ok"):
        return {"backend": "roku", "device": base_url, "status": "error", "http_status": response.get("status_code", 0)}
    root = ET.fromstring(response["text"])
    return {
        "backend": "roku", "device": base_url, "status": "ok",
        "friendly_name": _xml_text(root, "friendly-device-name") or _xml_text(root, "user-device-name"),
        "model": _xml_text(root, "model-name"), "power_mode": _xml_text(root, "power-mode"),
        "ecp_setting_mode": _xml_text(root, "ecp-setting-mode"),
    }


def _parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="Discover and control Roku devices over ECP.")
    parser.add_argument("action", choices=("discover", "info", "active", "keypress", "launch"))
    parser.add_argument("--device", help="Roku IP address, host, or URL")
    parser.add_argument("--key")
    parser.add_argument("--app")
    parser.add_argument("--app-id")
    parser.add_argument("--dry-run", action="store_true")
    parser.add_argument("--timeout", type=float, default=4.0)
    return parser


def main() -> int:
    args = _parser().parse_args()
    try:
        if args.action == "discover":
            result: Any = discover(timeout=args.timeout)
        elif not args.device:
            raise ValueError("--device is required for this action")
        elif args.action == "info":
            result = device_info(args.device, timeout=args.timeout)
        elif args.action == "active":
            result = active(args.device, timeout=args.timeout)
        elif args.action == "keypress":
            if not args.key:
                raise ValueError("--key is required for keypress")
            result = keypress(args.device, args.key, dry_run=args.dry_run, timeout=args.timeout)
        else:
            result = launch(args.device, app=args.app or "", app_id=args.app_id or "", dry_run=args.dry_run, timeout=args.timeout)
        print(json.dumps(result, indent=2, sort_keys=True))
        if isinstance(result, dict) and result.get("status") == "error":
            return 1
        return 0
    except (ValueError, ET.ParseError) as error:
        print(json.dumps({"status": "error", "error": str(error)}, indent=2))
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
