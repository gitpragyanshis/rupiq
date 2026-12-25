import subprocess
import unittest
from unittest.mock import patch

from share import check_web, demo_url


class ShareTests(unittest.TestCase):
    def setUp(self):
        self.resources = [
            dict(displayName=name, resourceType="Project", source=f"Rupiq.{name.title()}.csproj",
                 state="Running", healthStatus="Healthy", environment={"SeedSampleData": "True"},
                 urls=[dict(name="https", url=f"https://localhost:{port}")])
            for name, port in (("api", 7243), ("web", 50001))
        ]

    def test_only_web_is_forwarded(self):
        self.assertEqual(demo_url(self.resources[::-1]), "https://localhost:50001")

    def test_both_projects_must_confirm_demo(self):
        for project in self.resources:
            for environment in ({}, {"SeedSampleData": "False"}):
                with self.subTest(project=project["displayName"], environment=environment):
                    with patch.dict(project, environment=environment):
                        with self.assertRaises(ValueError):
                            demo_url(self.resources)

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
