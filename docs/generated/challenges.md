Challenge kinds from `ChallengeKindClassifier`. `healEligible` is false for every one of these. Turnstile's action in code is `skip_url`.

| Kind | recommendedAction |
|---|---|
| `rate_limit` | `retry_later` |
| `turnstile` | `skip_url` |
| `hcaptcha` | `stop` |
| `datadome` | `stop` |
| `js_challenge` | `try_browser` |
| `generic_challenge` | `try_browser` |
