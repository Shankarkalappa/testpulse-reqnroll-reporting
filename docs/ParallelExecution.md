# Parallel Execution

The store uses concurrent dictionaries and scenario-scoped `AsyncLocal` context. Independent scenarios can be recorded concurrently in one process; the repository includes a test that captures 500 concurrent scenarios.

Concurrent writes to one scenario are synchronized by the report store. Parallel safety applies within a single process; separate test-host processes and distributed workers require external aggregation or report aggregation. The reporting library does not control the test runner's parallel scheduling.

The standard Reqnroll hook writes the report at the end of the run. The report includes all captured scenario details in one HTML file, so browser performance depends on scenario count and the amount of logs, payloads, and attachments. Feature and outline detail views render in pages of 50 scenarios to limit browser layout work. Large logs, payloads, and attachments still affect file size and performance. Reports can contain sensitive test data and should use the same access controls as the source test artifacts.
