import subprocess
import unittest
from unittest.mock import patch

from share import check_web, demo_url


class ShareTests(unittest.TestCase):
    def setUp(self):
        self.resources = [
            dict(displayName=name, resourceType="Project", source=f"Rupiq.{name.title()}.csproj",
                 state="Running", healthStatus="Healthy",
                 urls=[dict(name="https", url=f"https://localhost:{port}")])
            for name, port in (("api", 7243), ("web", 50001))
        ]

    def test_only_web_is_forwarded(self):
        self.assertEqual(demo_url(self.resources[::-1]), "https://localhost:50001")

    @patch("share.subprocess.run")
    def test_shared_dashboard_cannot_switch_to_personal(self, run):
        run.return_value.stdout = b'<div class="demo-notice" data-sample>Back to personal</div>'
        with self.assertRaises(ValueError):
            check_web("https://localhost:50001", "/")
        run.return_value.stdout = b'<div class="demo-notice" data-sample>Sample data only</div>'
        check_web("https://localhost:50001", "/")

    def test_missing_duplicate_unhealthy_or_remote_web_is_rejected(self):
        api, web = self.resources
        for resources in ([api], [api, web, web], [api, dict(web, healthStatus="Unhealthy")],
                          [api, dict(web, urls=[dict(name="https", url="https://example.com")])]):
            with self.assertRaises(ValueError):
                demo_url(resources)

    @patch("share.subprocess.run")
    def test_personal_or_unavailable_origin_is_rejected(self, run):
        run.return_value.stdout = b"<span>Personal</span>"
        with self.assertRaises(ValueError):
            check_web("https://localhost:50001", "/")
        run.side_effect = subprocess.CalledProcessError(22, "curl")
        with self.assertRaises(subprocess.CalledProcessError):
            check_web("https://localhost:50001", "/health")
