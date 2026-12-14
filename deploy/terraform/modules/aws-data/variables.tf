variable "name" {
  description = "Prefix for every resource name."
  type        = string
  default     = "certael"
}

variable "vpc_id" {
  type = string
}

variable "private_subnet_ids" {
  description = "Private subnets in at least two availability zones."
  type        = list(string)
}

variable "client_security_group_ids" {
  description = "Security groups allowed to reach PostgreSQL and Redis (for example the EKS node or pod security group)."
  type        = list(string)
}

variable "postgres_engine_version" {
  type    = string
  default = "17.5"
}

variable "postgres_instance_class" {
  type    = string
  default = "db.r7g.large"
}

variable "postgres_storage_gb" {
  type    = number
  default = 100
}

variable "postgres_max_storage_gb" {
  type    = number
  default = 1000
}

variable "postgres_backup_retention_days" {
  description = "Automated backup and point-in-time recovery window."
  type        = number
  default     = 14
}

variable "redis_engine_version" {
  type    = string
  default = "7.1"
}

variable "redis_node_type" {
  type    = string
  default = "cache.r7g.large"
}

variable "deletion_protection" {
  type    = bool
  default = true
}

variable "create_backup_bucket" {
  description = "Create an encrypted, versioned S3 bucket for the Helm backup CronJob."
  type        = bool
  default     = true
}

variable "backup_retention_days" {
  type    = number
  default = 30
}

variable "tags" {
  type    = map(string)
  default = {}
}
