variable "namespace" {
  description = "Kubernetes namespace for Certael."
  type        = string
  default     = "certael"
}

variable "create_namespace" {
  description = "Create the namespace with the restricted Pod Security Standard."
  type        = bool
  default     = true
}

variable "release_name" {
  type    = string
  default = "certael"
}

variable "chart" {
  description = "Chart reference: a local path (for example ../../helm/certael) or an OCI reference."
  type        = string
  default     = null
}

variable "chart_version" {
  description = "Chart version when chart is a repository or OCI reference."
  type        = string
  default     = null
}

variable "image_tag" {
  description = "Certael image tag. Empty uses the chart appVersion."
  type        = string
  default     = ""
}

variable "environment" {
  description = "ASP.NET environment name for every workload."
  type        = string
  default     = "Production"
}

variable "tenants" {
  description = "Tenants processed by the workers. The first is the primary tenant."
  type        = list(string)
  validation {
    condition     = length(var.tenants) > 0 && alltrue([for tenant in var.tenants : can(regex("^[A-Za-z0-9._-]{1,128}$", tenant))])
    error_message = "List at least one tenant ID made of letters, digits, dot, underscore, or hyphen."
  }
}

variable "postgres_connection_string" {
  description = "Npgsql connection string for the Certael database."
  type        = string
  sensitive   = true
}

variable "redis_connection_string" {
  description = "StackExchange.Redis connection string."
  type        = string
  sensitive   = true
}

variable "extra_ca_certificates" {
  description = "PEM CA certificates appended to the trust bundle (client-certificate root, RDS CA, private PKI)."
  type        = list(string)
  default     = []
}

variable "install_nats" {
  description = "Install a three-node NATS JetStream cluster in the namespace."
  type        = bool
  default     = true
}

variable "nats_chart_version" {
  type    = string
  default = "1.3.7"
}

variable "nats_storage_size" {
  type    = string
  default = "20Gi"
}

variable "nats_url" {
  description = "Existing NATS URL when install_nats is false."
  type        = string
  default     = "nats://nats:4222"
}

variable "clickhouse_url" {
  description = "ClickHouse HTTP URL. Run ClickHouse with its own operator or a managed service."
  type        = string
}

variable "clickhouse_secret_name" {
  description = "Secret with ClickHouse username and password keys. Empty for none."
  type        = string
  default     = ""
}

variable "otel_endpoint" {
  description = "OTLP endpoint for metrics, traces, and logs. Empty disables export."
  type        = string
  default     = ""
}

variable "extra_values" {
  description = "Additional Helm values documents (YAML strings), applied after the module's values."
  type        = list(string)
  default     = []
}
