from __future__ import annotations

import socket
import unittest
from unittest import mock

import roku_control


class RokuControlTests(unittest.TestCase):
    def test_discovery_combines_ssdp_results_with_subnet_probe(self) -> None:
        class PartialSocket:
            def __init__(self, *_args, **_kwargs):
                self.pending = True

            def settimeout(self, _timeout): pass
            def bind(self, _address): pass
            def setsockopt(self, *_args): pass
            def sendto(self, *_args): pass
            def close(self): pass

            def recvfrom(self, _size):
                if self.pending:
                    self.pending = False
                    return b"HTTP/1.1 200 OK\r\nLOCATION: http://192.0.2.222:8060/\r\n\r\n", ("192.0.2.222", 1900)
                raise socket.timeout()

        def request(url, **_kwargs):
            if "192.0.2.222" in url:
                name = "Office TV"
            elif "192.0.2.192" in url:
                name = "Studio TV"
            else:
                return {"ok": False, "status_code": 0, "text": ""}
            return {"ok": True, "status_code": 200, "text": f"<device-info><friendly-device-name>{name}</friendly-device-name><model-name>Roku</model-name></device-info>"}

        addresses = [(socket.AF_INET, socket.SOCK_DGRAM, 17, "", ("192.0.2.168", 0))]
        with (
            mock.patch.object(roku_control.socket, "getaddrinfo", return_value=addresses),
            mock.patch.object(roku_control.socket, "socket", PartialSocket),
            mock.patch.object(roku_control, "_http_request", side_effect=request),
        ):
            devices = roku_control.discover(timeout=0.01)

        self.assertEqual({device["ip"] for device in devices}, {"192.0.2.192", "192.0.2.222"})

    def test_discovery_falls_back_to_local_subnet_when_ssdp_is_silent(self) -> None:
        class SilentSocket:
            def __init__(self, *_args, **_kwargs):
                pass

            def settimeout(self, _timeout):
                pass

            def bind(self, _address):
                pass

            def setsockopt(self, *_args):
                pass

            def sendto(self, *_args):
                pass

            def recvfrom(self, _size):
                raise socket.timeout()

            def close(self):
                pass

        device_xml = (
            "<device-info><friendly-device-name>Studio TV</friendly-device-name>"
            "<model-name>Roku Express</model-name><ecp-setting-mode>limited</ecp-setting-mode>"
            "</device-info>"
        )

        def request(url, **_kwargs):
            if url == "http://192.0.2.192:8060/query/device-info":
                return {"ok": True, "status_code": 200, "text": device_xml}
            return {"ok": False, "status_code": 0, "text": ""}

        addresses = [(socket.AF_INET, socket.SOCK_DGRAM, 17, "", ("192.0.2.168", 0))]
        with (
            mock.patch.object(roku_control.socket, "getaddrinfo", return_value=addresses),
            mock.patch.object(roku_control.socket, "socket", SilentSocket),
            mock.patch.object(roku_control, "_http_request", side_effect=request),
        ):
            devices = roku_control.discover(timeout=0.01)

        self.assertEqual(devices[0]["ip"], "192.0.2.192")

    def test_discovery_sends_ssdp_on_each_local_ipv4_interface(self) -> None:
        class FakeSocket:
            def __init__(self, *_args, **_kwargs):
                self.local_ip = ""
                self.pending: list[tuple[bytes, tuple[str, int]]] = []

            def settimeout(self, _timeout):
                return None

            def bind(self, address):
                self.local_ip = str(address[0])

            def setsockopt(self, _level, _option, _value):
                return None

            def sendto(self, _message, _address):
                if self.local_ip == "192.0.2.168":
                    self.pending.append(
                        (
                            b"HTTP/1.1 200 OK\r\nLOCATION: http://192.0.2.34:8060/\r\n"
                            b"SERVER: Roku/15.3.4\r\nUSN: uuid:roku:ecp:studio-tv\r\n\r\n",
                            ("192.0.2.34", 1900),
                        )
                    )

            def recvfrom(self, _size):
                if self.pending:
                    return self.pending.pop(0)
                raise socket.timeout()

            def close(self):
                return None

        device_xml = (
            "<device-info><friendly-device-name>Studio TV</friendly-device-name>"
            "<model-name>Roku Express</model-name><ecp-setting-mode>limited</ecp-setting-mode>"
            "</device-info>"
        )
        addresses = [
            (socket.AF_INET, socket.SOCK_DGRAM, 17, "", ("198.51.100.1", 0)),
            (socket.AF_INET, socket.SOCK_DGRAM, 17, "", ("192.0.2.168", 0)),
        ]

        with (
            mock.patch.object(roku_control.socket, "getaddrinfo", return_value=addresses),
            mock.patch.object(roku_control.socket, "socket", FakeSocket),
            mock.patch.object(roku_control, "_http_request", side_effect=lambda url, **_kwargs: (
                {"ok": True, "status_code": 200, "text": device_xml}
                if "192.0.2.34" in url else {"ok": False, "status_code": 0, "text": ""}
            )),
        ):
            devices = roku_control.discover(timeout=0.01)

        self.assertEqual(
            devices,
            [
                {
                    "base_url": "http://192.0.2.34:8060",
                    "ecp_setting_mode": "limited",
                    "friendly_name": "Studio TV",
                    "ip": "192.0.2.34",
                    "location": "http://192.0.2.34:8060/",
                    "model": "Roku Express",
                    "port": 8060,
                    "server": "Roku/15.3.4",
                    "usn": "uuid:roku:ecp:studio-tv",
                }
            ],
        )

    def test_resolve_device_matches_friendly_name_case_insensitively(self) -> None:
        devices = [
            {"friendly_name": "Studio TV", "ip": "192.0.2.192", "base_url": "http://192.0.2.192:8060"},
            {"friendly_name": "Office TV", "ip": "192.0.2.222", "base_url": "http://192.0.2.222:8060"},
        ]

        resolved = roku_control.resolve_device("studio tv", devices)

        self.assertEqual(
            resolved,
            {"friendly_name": "Studio TV", "ip": "192.0.2.192", "base_url": "http://192.0.2.192:8060"},
        )

    def test_keypress_dry_run_builds_request_without_sending(self) -> None:
        with mock.patch.object(roku_control, "_http_request") as request:
            result = roku_control.keypress("192.0.2.192", "home", dry_run=True)

        request.assert_not_called()
        self.assertEqual(
            result,
            {
                "backend": "roku",
                "device": "http://192.0.2.192:8060",
                "http_method": "POST",
                "key": "Home",
                "operation": "keypress",
                "status": "planned",
                "url": "http://192.0.2.192:8060/keypress/Home",
            },
        )

    def test_keypress_403_reports_roku_network_control_setting(self) -> None:
        with mock.patch.object(
            roku_control,
            "_http_request",
            return_value={"ok": False, "status_code": 403, "text": ""},
        ):
            result = roku_control.keypress("192.0.2.192", "home")

        self.assertEqual(
            result,
            {
                "backend": "roku",
                "device": "http://192.0.2.192:8060",
                "error": (
                    "Roku blocked network control. On the Roku, enable Settings > System > Advanced system "
                    "settings > Control by mobile apps > Network access."
                ),
                "http_status": 403,
                "key": "Home",
                "operation": "keypress",
                "status": "error",
            },
        )

    def test_active_reports_current_app(self) -> None:
        active_xml = (
            "<active-app><app id=\"837\" type=\"appl\" version=\"2.25.335\">YouTube</app></active-app>"
        )
        with mock.patch.object(
            roku_control,
            "_http_request",
            return_value={"ok": True, "status_code": 200, "text": active_xml},
        ):
            result = roku_control.active("192.0.2.34")

        self.assertEqual(
            result,
            {
                "app": {"id": "837", "name": "YouTube", "type": "appl", "version": "2.25.335"},
                "backend": "roku",
                "device": "http://192.0.2.34:8060",
                "http_status": 200,
                "status": "ok",
            },
        )

    def test_launch_known_app_dry_run(self) -> None:
        with mock.patch.object(roku_control, "_http_request") as request:
            result = roku_control.launch("192.0.2.34", app="YouTube", dry_run=True)

        request.assert_not_called()
        self.assertEqual(
            result,
            {
                "app_id": "837",
                "backend": "roku",
                "device": "http://192.0.2.34:8060",
                "http_method": "POST",
                "operation": "launch",
                "status": "planned",
                "url": "http://192.0.2.34:8060/launch/837",
            },
        )


if __name__ == "__main__":
    unittest.main()
