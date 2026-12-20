# Platform support desk

## Read-only platform support API

The platform support desk is intentionally read-only in this increment. Both endpoints require the existing Entra-backed `platform-admin` policy and use `PlatformDbContext`, which connects with the separately credentialed `aurqythguard_platform` PostgreSQL role.

- `GET /api/v1/platform/support/tickets`: paginated cross-tenant ticket queue. Optional filters: `tenantId`, `status`, `priority`, and `search`; pagination: `page`, `pageSize`.
- `GET /api/v1/platform/support/tickets/{ticketId}`: ticket details and public conversation messages.

Migration 023 grants the platform role SELECT only on `support_tickets` and `support_ticket_messages`, with explicit platform read policies. It does not grant write privileges or access to investigation records. The API excludes messages marked internal from the platform detail response. Tenant API RLS and the tenant runtime role are unchanged.

Ticket requester and assignee identifiers are returned as opaque IDs; user email addresses, password/security fields, and other user records are not exposed.
