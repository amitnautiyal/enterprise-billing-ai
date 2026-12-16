import pytest
from fastapi.testclient import TestClient

from main import app
from settings import get_settings


# Moved here from test_api.py so every test file can use it
@pytest.fixture
def client():
    get_settings.cache_clear()               # don't reuse settings from another test
    with TestClient(app) as test_client:     # "with" runs startup and shutdown
        yield test_client
    app.dependency_overrides.clear()         # remove fakes afterwards