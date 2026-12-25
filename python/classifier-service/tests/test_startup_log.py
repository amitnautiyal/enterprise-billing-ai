import logging

import main
from fastapi.testclient import TestClient
from settings import Settings  # adjust to the module that defines Settings


# Pretend someone later adds a secret field: it must NOT appear in the log
class SettingsWithSecret(Settings):
    api_key: str = "CANARY-unlisted-field"


def test_startup_log_is_allow_listed(monkeypatch, caplog):
    # A second canary: a password hidden inside the provider URL
    settings = SettingsWithSecret(
        ollama_base_url="http://user:CANARY-password@127.0.0.1:11434/v1/"
    )
    # monkeypatch swaps main's get_settings for this test only, then restores it
    monkeypatch.setattr(main, "get_settings", lambda: settings)
    caplog.set_level(logging.INFO)

    with TestClient(main.app):  # entering the block runs the startup code (lifespan)
        pass

    assert (
        "ollama=127.0.0.1:11434" in caplog.text
    )  # positive control: host and port are logged
    assert "CANARY" not in caplog.text  # neither secret is
