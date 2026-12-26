"""Offline integration checks against a local Rupiq demo with the API key disabled."""

import base64
from concurrent.futures import ThreadPoolExecutor
import http.client
import json
import sys
import time
from urllib.parse import urlsplit


def request(path, guest=None, data=None, expected=(200,), method=None):
    headers = {"X-Rupiq-Client": "Blazor", "Content-Type": "application/json"}
    if guest:
        headers["X-Rupiq-Guest"] = guest
    if isinstance(data, bytes):
        headers["Content-Type"] = "multipart/form-data; boundary=rupiq"
        data = (b'--rupiq\r\nContent-Disposition: form-data; name="file"; filename="photo.jpg"\r\n'
                b'Content-Type: image/jpeg\r\n\r\n' + data + b'\r\n--rupiq--\r\n')
    elif data is not None:
        data = json.dumps(data).encode()
    transport = http.client.HTTPSConnection if origin.scheme == "https" else http.client.HTTPConnection
    connection = transport(origin.hostname, origin.port, timeout=15)
    try:
        connection.request(method or ("GET" if data is None else "POST"), "/api/" + path, data, headers)
        response = connection.getresponse()
        body = response.read()
        if response.status not in expected:
            raise AssertionError((path, response.status, expected))
        if len(expected) > 1:
            return response.status
        if path == "demo/session":
            return body.decode()
        if body and "application/json" in response.getheader("Content-Type", ""):
            return json.loads(body)
        return body
    finally:
        connection.close()


def wait_for(read, ready):
    for _ in range(45):
        value = read()
        if ready(value):
            return value
        time.sleep(1)
    raise TimeoutError("Background processing did not finish")


def batch(guest):
    request("demo/inbox", guest, {}, (202,))
    return wait_for(lambda: request("demo/inbox", guest)["messages"],
                    lambda rows: all(m["status"] != "Processing" for m in rows))


def count(guest):
    return len(request("expenses", guest)["expenses"])


def verify(a, b):
    assert a != b and request("demo/session", a, {}) == a
    request("expenses", expected=(401,))
    before = count(a)
    assert before == count(b)
    config = request("demo/inbox", a)
    if config["live"] or config["remaining"] != 2 or config["financialEmailCount"] != 10:
        raise SystemExit("Requires an empty Sarvam API key and two batches with ten financial emails each.")
    messages = batch(a)
    assert len(messages) == config["emailCount"] and not request("demo/inbox", b)["messages"]
    lines = [line for m in messages for line in m["lines"]]
    assert sum(m["status"] == "Skipped" for m in messages) == config["emailCount"] - 10
    assert sum(m["status"] == "Review" for m in messages) == 2
    assert len(lines) == 9 and sum(line["linked"] for line in lines) == 2
    assert count(a) == before + 7 and count(b) == before
    item = next(line for line in lines if line["merchant"] == "Mango Leaf Cafe")
    payload = {k: item[k] for k in ("merchant", "amountMinor", "spentOn", "category")}
    match = request("expenses", a, payload, (409,))[0]
    link = dict(payload, matchId=match["id"])
    assert request("expenses", a, link)["id"] == match["id"]

    # Simulate the confirmed OCR fields via manual review, without external inference.
    image = base64.b64decode(request("demo/documents", a)["documents"][0]["image"])
    path = "bills/?language=indic&handwritten=false&camera=false"
    bill = request(path, a, image)
    assert request(path, a, image)["duplicate"]
    path = "bills/" + bill["id"]
    request(path, b, expected=(404,))
    wait_for(lambda: request(path, a), lambda row: row["stage"] == "Failed")
    request(path + "/actions/manual", a, {})
    assert request(path + "/confirm", a, payload, (409,))[0]["id"] == match["id"]
    request(path + "/confirm", a, link)
    assert count(a) == before + 7
    statement = next(m for m in messages if m["subject"] == "Account statement")
    preview = "bills/" + statement["billId"] + "/preview"
    assert request(preview, a).startswith(b"\xff\xd8")
    request(preview, b, expected=(404,))
    print("Verified statement, email, manual entry, upload and guest isolation.")

    payload.update(amountMinor=172311, merchant="Testing")
    with ThreadPoolExecutor(2) as pool:
        results = pool.map(lambda _: request("expenses", b, payload, (200, 409)), range(2))
        assert sorted(results) == [200, 409]
    request("expenses", b, dict(payload, matchId="00000000-0000-0000-0000-000000000000"))
    assert count(b) == before + 2
    messages = batch(a)
    request("demo/inbox", a, {}, (429,))
    pending = [line for m in messages for line in m["lines"] if line["pending"]]
    assert pending
    for line in pending:
        path = "demo/inbox/resolve/" + line["id"]
        decision = {"expenseId": line["matches"][0]["id"]}
        request(path, b, decision, (409,))
        previous = count(a)
        request(path, a, decision)
        request(path, a, decision, (409,))
        assert count(a) == previous
    manual = request("expenses", b)["expenses"]
    for months in (6, 3):
        settings = dict(months=months, monthlyRupees=50000, percentages=[0, 30, 60, 10, 0])
        request("demo/history", b, settings, (204,))
        dashboard = request("expenses", b)
        generated = [row for row in dashboard["expenses"] if row not in manual]
        assert dashboard["hasHistory"] and len({row["spentOn"][:7] for row in generated}) == months
        assert not request("expenses", a)["hasHistory"]
    request("demo/history", b, expected=(204,), method="DELETE")
    assert request("expenses", b)["expenses"] == manual
    request("demo/reset", a, {}, (204,))
    request("expenses", a, expected=(401,))
    assert count(b) == before + 2
    print("Verified concurrent writes, separate purchases, review, limits and reset.")


if __name__ == "__main__":
    origin = urlsplit(sys.argv[1] if len(sys.argv) == 2 else "")
    if (not __debug__ or origin.scheme not in ("http", "https")
            or origin.hostname not in ("localhost", "127.0.0.1") or not origin.port):
        raise SystemExit("Usage: python3 scripts/check_inbox.py http://localhost:<demo-api-port>")
    first = request("demo/session", data={})
    second = request("demo/session", data={})
    try:
        verify(first, second)
    finally:
        for token in (first, second):
            request("demo/reset", token, {}, (204, 401))
