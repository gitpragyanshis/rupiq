"""Share only the running Rupiq demo. Never accept a user-supplied port."""

import json
import re
import shutil
import subprocess
import sys
from pathlib import Path

APPHOST = Path(__file__).resolve().parents[1] / "src/Rupiq.AppHost/Rupiq.AppHost.csproj"


def demo_url(resources):
    for name, project in (("api", "Rupiq.Api.csproj"), ("web", "Rupiq.Web.csproj")):
        matches = [r for r in resources if r.get("displayName") == name]
        if len(matches) != 1:
            raise ValueError(f"Expected exactly one {name} resource.")
        resource = matches[0]
        if (resource.get("resourceType") != "Project" or resource.get("source") != project
                or resource.get("state") != "Running" or resource.get("healthStatus") != "Healthy"):
            raise ValueError(f"The Rupiq {name} project is missing or unhealthy.")
        if str(resource.get("environment", {}).get("SeedSampleData")).lower() != "true":
            raise ValueError(f"Demo mode is not confirmed for {name}. Personal mode cannot be shared.")
        if name == "web":
            urls = [item["url"] for item in resource["urls"] if item.get("name") == "https"]
            if len(urls) != 1 or not re.fullmatch(r"https://localhost:[1-9][0-9]{0,4}", urls[0]):
                raise ValueError("Expected one local HTTPS web endpoint.")
            return urls[0]


def check_web(url, path):
    # Simulate a Cloudflare request so the personal-mode guard also applies to this probe.
    response = subprocess.run(
        ["curl", "-q", "--noproxy", "*", "--max-time", "5", "-fsS",
         "-H", "CF-Ray: rupiq-demo-check", url + path],
        stdout=subprocess.PIPE, check=True,
    )
    if path == "/" and b'class="demo-notice">Shared demo' not in response.stdout:
        raise ValueError("The running dashboard did not confirm the sample ledger.")
    if path == "/health" and response.stdout.strip() != b"Healthy":
        raise ValueError("Demo health check failed.")


def main():
    for tool in ("aspire", "curl", "cloudflared"):
        if not shutil.which(tool):
            raise ValueError(f"Install {tool} and add it to PATH. See README.md.")
    result = subprocess.run(
        ["aspire", "describe", "--apphost", str(APPHOST), "--format", "json", "--non-interactive"],
        stdout=subprocess.PIPE, check=True, timeout=20,
    )
    url = demo_url(json.loads(result.stdout)["resources"])
    check_web(url, "/")
    check_web(url, "/health")
    print(f"Sharing {url} (shared demo only). Press Ctrl+C to stop sharing.", flush=True)
    tunnel = subprocess.Popen(["cloudflared", "tunnel", "--no-autoupdate", "--url", url])
    try:
        while True:
            try:
                return tunnel.wait(timeout=5)
            except subprocess.TimeoutExpired:
                check_web(url, "/health")
    finally:
        if tunnel.poll() is None:
            tunnel.terminate()
            try:
                tunnel.wait(timeout=5)
            except subprocess.TimeoutExpired:
                tunnel.kill()
                tunnel.wait()


if __name__ == "__main__":
    try:
        sys.exit(main())
    except KeyboardInterrupt:
        sys.exit(0)
    except (OSError, subprocess.SubprocessError, ValueError, KeyError, TypeError, AttributeError) as error:
        print(f"Cannot share Rupiq. {error}\nRun make demo and wait for healthy web and API resources.",
              file=sys.stderr)
        sys.exit(1)
