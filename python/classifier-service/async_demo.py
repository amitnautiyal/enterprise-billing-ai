import asyncio  # Python's async runtime (the "event loop")
import time  # clocks, and the blocking sleep


# "async def" is like "async Task<string>"
async def model_call(name: str) -> str:
    print(f"    start {name}")
    await asyncio.sleep(1)      # like await Task.Delay(1000): the loop stays free
    print(f"    end {name}")
    return name


# Looks async, but blocks inside (a deliberate mistake)
async def blocking_call(name: str) -> str:
    time.sleep(1)               # like Thread.Sleep(1000)
    return name


# An ordinary synchronous function, like an old library with no async API
def sync_call(name: str) -> str:
    time.sleep(1)
    return name


async def case_a():             # one await after another
    await model_call("a")
    await model_call("b")


async def case_b():             # create both first, await later
    a = model_call("a")
    b = model_call("b")
    print("    both created")
    await a
    await b


async def case_c():             # three together
    await asyncio.gather(model_call("a"), model_call("b"), model_call("c"))


async def case_d():             # three together, using the blocking version
    await asyncio.gather(blocking_call("a"), blocking_call("b"), blocking_call("c"))


async def case_e():             # run the sync function on worker threads
    # one to_thread call for each of the letters a, b, c
    await asyncio.gather(*(asyncio.to_thread(sync_call, n) for n in "abc"))


async def case_f():             # give up after 0.5 seconds
    try:
        async with asyncio.timeout(0.5):
            await model_call("a")
    except TimeoutError:        # like catching OperationCanceledException
        print("    timed out")


async def main():
    # run each case in turn and time it
    for case in (case_a, case_b, case_c, case_d, case_e, case_f):
        print(case.__name__)
        started = time.perf_counter()        # like Stopwatch.StartNew()
        await case()
        print(f"    took {time.perf_counter() - started:.1f} s")


asyncio.run(main())             # starts the event loop and runs main to completion