output "postgres_endpoint" {
  value = aws_db_instance.postgres.address
}

output "postgres_admin_connection_string" {
  description = "Npgsql connection string for the admin role. Create a least-privilege runtime role (see docs/production-deployment.md) and use that in production."
  value = join(";", [
    "Host=${aws_db_instance.postgres.address}",
    "Port=${aws_db_instance.postgres.port}",
    "Database=certael",
    "Username=${aws_db_instance.postgres.username}",
    "Password=${random_password.postgres.result}",
    "SSL Mode=VerifyFull",
  ])
  sensitive = true
}

output "redis_connection_string" {
  description = "StackExchange.Redis connection string (TLS, auth token)."
  value       = "${aws_elasticache_replication_group.redis.primary_endpoint_address}:6379,ssl=true,password=${random_password.redis.result},abortConnect=false"
  sensitive   = true
}

output "kms_key_arn" {
  value = aws_kms_key.certael.arn
}

output "backup_bucket" {
  value = var.create_backup_bucket ? aws_s3_bucket.backups[0].bucket : null
}
