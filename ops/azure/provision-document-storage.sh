#!/usr/bin/env bash
set -euo pipefail

: "${AZURE_STORAGE_ACCOUNT:?Set AZURE_STORAGE_ACCOUNT}"
: "${AZURE_RESOURCE_GROUP:?Set AZURE_RESOURCE_GROUP}"
: "${AZURE_API_IDENTITY_PRINCIPAL_ID:?Set API managed identity principal/object ID}"
: "${AZURE_DOCUMENT_CONTAINER:?Set AZURE_DOCUMENT_CONTAINER}"

command -v az >/dev/null || { echo "Azure CLI (az) is required." >&2; exit 1; }

account_id="$(az storage account show \
  --name "$AZURE_STORAGE_ACCOUNT" \
  --resource-group "$AZURE_RESOURCE_GROUP" \
  --query id -o tsv)"

# Ensure anonymous/public blob access is disabled at the account boundary.
az storage account update \
  --name "$AZURE_STORAGE_ACCOUNT" \
  --resource-group "$AZURE_RESOURCE_GROUP" \
  --allow-blob-public-access false \
  --min-tls-version TLS1_2 >/dev/null

# Create the private container using the operator's interactive/admin identity.
az storage container create \
  --account-name "$AZURE_STORAGE_ACCOUNT" \
  --name "$AZURE_DOCUMENT_CONTAINER" \
  --auth-mode login \
  --public-access off >/dev/null

container_scope="${account_id}/blobServices/default/containers/${AZURE_DOCUMENT_CONTAINER}"

# Scope data-plane access to this container, not the subscription or account.
az role assignment create \
  --assignee-object-id "$AZURE_API_IDENTITY_PRINCIPAL_ID" \
  --assignee-principal-type ServicePrincipal \
  --role "Storage Blob Data Contributor" \
  --scope "$container_scope" >/dev/null

printf 'Private container provisioned. Managed identity role assignment requested at: %s\n' "$container_scope"
printf 'Allow time for RBAC propagation, then validate a private upload/download/delete acceptance test.\n'
