from contextvars import ContextVar  # Python's AsyncLocal<T>

# Holds the current request's ID. "-" is the value when no request is active
request_id_var: ContextVar[str] = ContextVar("request_id", default="-")
