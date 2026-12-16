import asyncio  # runs async code
import time  # for timing each call

from openai import AsyncOpenAI  # async client, similar to using HttpClient with await

from settings import get_settings  # our existing settings


async def main():
    settings = get_settings()

    # "async with" closes the client's connections at the end, like "await using" in C#
    async with AsyncOpenAI(
        base_url=settings.ollama_base_url,
        api_key="ollama",                  # the SDK requires a value; local Ollama ignores it
        timeout=settings.timeout_seconds,  # replaces the 10-minute default
        max_retries=0,                     # no hidden retries
    ) as client:

        # Run the same request twice: first with the normal cap, then with a tiny one
        for cap in (settings.max_output_tokens, 10):
            started = time.perf_counter()  # like Stopwatch.StartNew()

            response = await client.chat.completions.create(
                model=settings.model,
                messages=[
                    # "system" holds our instructions, "user" holds the customer text
                    {"role": "system", "content": "Classify the billing message. Reply in JSON."},
                    {"role": "user", "content": "I was charged twice for INV-1001."},  # made-up text
                ],
                temperature=0,     # as repeatable as possible
                max_tokens=cap,    # output limit
            )

            choice = response.choices[0]   # we only ever get one answer
            # Printing model output is acceptable ONLY here, because the input is made up
            print(f"--- cap {cap}, took {time.perf_counter() - started:.1f} s")
            print("finish_reason:", choice.finish_reason)
            print("tokens in/out:", response.usage.prompt_tokens, response.usage.completion_tokens)
            print(choice.message.content)


asyncio.run(main())   # start the event loop and run main