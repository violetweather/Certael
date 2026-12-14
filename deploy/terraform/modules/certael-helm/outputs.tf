output "namespace" {
  value = local.namespace
}

output "release_name" {
  value = helm_release.certael.name
}

output "api_service_name" {
  description = "Layer-4 Service that exposes the mTLS API."
  value       = "${helm_release.certael.name}-api"
}
