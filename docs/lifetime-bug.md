# Part 4: the RequestContext lifetime bug

## The bug

```csharp
builder.Services.AddSingleton<RequestContext>(); // wrong
builder.Services.AddScoped<RequestContext>();    // right
```

The whole bug and the whole fix are this one line.

## Incorrect behavior

20 users each process one order at the same time. Output of the failing test in commit `205deeb`:

```text
Failed Parallel_users_each_get_their_own_identity_and_correlation_id
Expected: ["customer-1", "customer-2", "customer-3", "customer-4", "customer-5", ...]
Actual:   ["customer-20", "customer-20", "customer-20", "customer-20", "customer-20", ...]
```

The customer who appears changes between runs. The other 26 tests still passed, because none of them compares users who overlap.

To see it fail, run this, then return with `git switch -`:

```text
git switch --detach 205deeb
dotnet test
```

## Why it happens

With a Singleton, all requests share one object, and the last one to write wins:

| Time | Alice's request | Bob's request | `UserId` in the shared object |
|---|---|---|---|
| 1 | Middleware writes `alice` | | `alice` |
| 2 | Waits in `Task.Delay` | | `alice` |
| 3 | | Middleware writes `bob` | `bob` |
| 4 | Reads the user for the result | | `bob`, which is wrong |

A lock would not help. Each single read and write is fine; the mistake is sharing the object at all.

## Impact in production

- Orders are recorded under the wrong user, so audit and billing data is wrong, and one user sees another's identity.
- Requests share a correlation ID, so the logs mislead whoever investigates.
- Nothing crashes and every response is 200, so no error alert fires.
- It depends on requests overlapping. It is easy to miss on a developer's computer and gets worse with traffic.

Access checks still work, because policies read `HttpContext.User` and not `RequestContext`. If they used `RequestContext`, this bug could also give one user another's permissions.

## Does scope validation catch it?

**No.** `ValidateScopes` and `ValidateOnBuild` are on in every environment, and the service still starts. They look for a Singleton that depends on a Scoped service. `RequestContext` has no dependencies, so it is a valid Singleton to the container, which cannot know that its data belongs to one request.

A related mistake is caught: with `OrderProcessor` as Singleton and `RequestContext` as Scoped, the service refuses to start with `Cannot consume scoped service`.

Both cases are kept as tests in `RequestIsolationTests`.

## Fix and prevention

`RequestContext` is Scoped again. The test with parallel users now guards it, because the container cannot.
