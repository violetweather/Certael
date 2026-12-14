terraform {
  required_version = ">= 1.6"
  required_providers {
    helm       = { source = "hashicorp/helm", version = ">= 3.0.0" }
    kubernetes = { source = "hashicorp/kubernetes", version = ">= 2.30.0" }
  }
}

resource "kubernetes_namespace_v1" "certael" {
  count = var.create_namespace ? 1 : 0
  metadata {
    name = var.namespace
    labels = {
      "app.kubernetes.io/part-of"          = "certael"
      "pod-security.kubernetes.io/enforce" = "restricted"
    }
  }
}

locals {
  namespace = var.create_namespace ? kubernetes_namespace_v1.certael[0].metadata[0].name : var.namespace
}

# Connection strings are the only secret this module writes. Signing keys, TLS
# material, and console credentials should come from your secret manager (for
# example External Secrets Operator) and are referenced by name.
resource "kubernetes_secret_v1" "connection_strings" {
  metadata {
    name      = "certael-connection-strings"
    namespace = local.namespace
    labels    = { "app.kubernetes.io/part-of" = "certael" }
  }
  data = {
    postgres = var.postgres_connection_string
    redis    = var.redis_connection_string
  }
  type = "Opaque"
}

resource "kubernetes_secret_v1" "trust" {
  count = length(var.extra_ca_certificates) > 0 ? 1 : 0
  metadata {
    name      = "certael-trust"
    namespace = local.namespace
  }
  data = { for index, pem in var.extra_ca_certificates : "ca-${index}.crt" => pem }
}

resource "helm_release" "nats" {
  count            = var.install_nats ? 1 : 0
  name             = "nats"
  namespace        = local.namespace
  repository       = "https://nats-io.github.io/k8s/helm/charts/"
  chart            = "nats"
  version          = var.nats_chart_version
  create_namespace = false
  values = [yamlencode({
    config = {
      cluster   = { enabled = true, replicas = 3 }
      jetstream = { enabled = true, fileStore = { pvc = { size = var.nats_storage_size } } }
    }
  })]
}

resource "helm_release" "certael" {
  name             = var.release_name
  namespace        = local.namespace
  chart            = coalesce(var.chart, "${path.module}/../../../helm/certael")
  version          = var.chart_version
  create_namespace = false
  atomic           = true
  timeout          = 900
  values = concat([yamlencode({
    global  = { imageTag = var.image_tag, environment = var.environment }
    tenants = var.tenants
    otel    = { endpoint = var.otel_endpoint }
    nats    = { url = var.install_nats ? "nats://nats.${local.namespace}.svc:4222" : var.nats_url }
    clickhouse = {
      url            = var.clickhouse_url
      existingSecret = var.clickhouse_secret_name
    }
    trust             = { clientCaSecret = length(var.extra_ca_certificates) > 0 ? kubernetes_secret_v1.trust[0].metadata[0].name : "" }
    connectionStrings = { existingSecret = kubernetes_secret_v1.connection_strings.metadata[0].name }
  })], var.extra_values)

  depends_on = [helm_release.nats]
}
