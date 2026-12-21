# CyFin channel contract

CyFin is built so that the website, a mobile app, USSD and WhatsApp all use the same back-end services. The browser (or any other client) is a thin layer: **no legal rule is enforced only in a client.** A new channel is a new client of the same API.

## The rules every channel follows

1. **Same API.** A channel calls the same endpoints as the website. Business rules (limits, pricing, affordability, step-up checks, signing rules, payment allocation, notice delivery) live in the services under `LoanManagement.Api/Services`, not in controllers or in the Angular app.
2. **Say which channel you are.** Send the header `X-Channel` with one of `Website`, `Mobile`, `Ussd`, `WhatsApp`. If it is missing, consumers are treated as `Website` and signed-in staff as `Staff`. An unknown value is refused with 400. `Staff` and `Telephone` are refused with 403 unless the caller is signed in as staff. The channel is stored on the application and on journey events.
3. **Ask what the channel can do.** `GET /api/public/channels` returns the capability table (also in `Services/Nca/ChannelRules.cs`). A client should hide what its channel cannot do, but the **server refuses it anyway**.

| Channel | Full forms | Advanced e-signature | Document upload | One-time PIN check | Notes |
|---|---|---|---|---|---|
| Website | yes | yes | yes | yes | |
| Mobile app | yes | yes | yes | yes | |
| USSD | no | no | no | yes | Cannot show a prescribed form or sign. Hands off to a secure link. Messages up to 182 characters. |
| WhatsApp | no | no | yes | yes | Cannot carry an advanced electronic signature. Hands off to a secure link for signing. Messages up to 4096 characters. |
| Staff assisted | yes | yes | yes | yes | Also allows an in-person signature recorded by staff. |
| Telephone (staff assisted) | no | yes | no | yes | |

What this means in practice:

- An agreement can only be signed with an **advanced electronic signature** (website, mobile) or **in person with staff**. Signing on USSD or WhatsApp is refused by the service with a clear message, so the customer is sent to the website or app.
- Anything that decides where legal documents go (contact details, delivery choices, bank details) needs a **one-time PIN step-up token** (`/api/consumer/step-up/*`). The token is single use and lasts 10 minutes.
- Required legal notices keep their legal route (for example a section 129 default notice by registered mail or personal delivery). The message centre copy is only a courtesy copy.
- Consumers only ever reach their own data. Every consumer endpoint starts from the signed-in applicant's own customer record.

## Authentication

- `POST /api/auth/login` returns a short-lived JWT. Send it as `Authorization: Bearer <token>`.
- New consumers register with `POST /api/consumer/register` (identity number, cell phone, email, password), then verify the phone and email with one-time PINs.
- Five wrong passwords lock an account for 15 minutes. Sign-up, PIN and recovery endpoints are rate limited.
- The only endpoints that do not need a token are listed in `EndpointProtectionTests` (sign-in, sign-up, recovery, the public site and the payment gateway callback, which is checked by an HMAC signature).

## What a new channel has to build

1. Sign-up and sign-in with PIN verification (`/api/consumer/*`).
2. The application journey (`/api/journey/*`): amount and term, details, declarations, evidence, submit, status.
3. Quotation, understanding check, insurance and marketing choices, agreement review and signing (where the channel allows it).
4. Bank details, debit order authority and payout status (`/api/banking/*`).
5. Payments and settlement (`/api/pay/*`).
6. The dashboard, requests and documents (`/api/portal/*`) and the inbox (`/api/communications/*`).

OpenAPI is published at `/openapi/v1.json` in Development. All times are UTC. Money is rand with two decimals. Text for consumers is plain language and comes from the server in the consumer's chosen language where a translation exists.

## Adding a channel

1. Add it to `ApplicationChannel` and to the table in `ChannelPolicy` with the honest capabilities.
2. Make the client send `X-Channel`.
3. Add tests that the services refuse what the channel cannot do (see `ChannelTests`).
4. Do not copy a rule into the client. If the client needs to know something, expose it from the API.
