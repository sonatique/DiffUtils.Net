# Security policy

## Supported versions

Security fixes are made for the latest release on NuGet.

## Reporting a vulnerability

Report vulnerabilities through GitHub's private vulnerability reporting:

1. Open the **Security** tab of this repository.
2. Choose **Advisories** and then **Report a vulnerability**.

Do not open a public issue for a vulnerability. The report stays private until
a fix is ready and an advisory is published.

Please include the package and version, the platform, the command or API call
that triggers the problem, and the expected and observed behavior. A minimal
reproduction helps more than a description.

## Scope

This project is a managed port of GNU diffutils. A difference from GNU
diffutils 3.12 in output, diagnostics or exit status is a correctness bug, not
a security issue, unless it lets untrusted input cause memory exhaustion, a
hang, or a file to be written outside the path the user named. Report those as
vulnerabilities; report other conformance gaps as ordinary bugs.
