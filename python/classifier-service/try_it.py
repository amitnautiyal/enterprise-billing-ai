import httpx  # HTTP client, similar to HttpClient

URL = "http://127.0.0.1:8000/classify"

# Each case is a name and the raw body text to send
CASES = {
    "valid": '{"message": "Where is INV-1001?"}',
    "blank": '{"message": "   "}',
    "number": '{"message": 123}',
    "extra field": '{"message": "Hi", "priority": "High"}',
    "broken JSON": '{"message": ',
}

for name, body in CASES.items():  # loop over name and body pairs
    response = httpx.post(
        URL,
        content=body,
        timeout=70,  # wait longer than the service does
        headers={"Content-Type": "application/json"},
    )
    print(f"{name}: {response.status_code}\n  {response.text}")
