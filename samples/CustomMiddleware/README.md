# Custom Middleware

This sample demonstrates how to create and register custom middleware in the invocation pipeline.

- `MyCustomMiddleware` runs for every invocation.
- `ExceptionHandlingMiddleware` handles exceptions for HTTP invocations.
- `StampHttpHeaderMiddleware` adds an HTTP response header and is registered only for HTTP triggers.
- `ServiceBusMessageMiddleware` uses `BindInputAsync<ServiceBusReceivedMessage>` to read the trigger message and log its ID before the function runs. It is registered only for Service Bus triggers.

## Running the Service Bus example

Set `sbconnection` in `local.settings.json` to a Service Bus connection string, create a queue named `test`, and run `func start`. Send a message to the queue and check that the middleware and `Function1` both log its message ID. Configure `AzureWebJobsStorage` as required by the Functions host.
