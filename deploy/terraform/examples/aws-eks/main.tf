# Example: Certael on an existing Amazon EKS cluster with RDS PostgreSQL and
# ElastiCache Redis. ClickHouse and the OTLP collector are assumed to exist.
#
#   terraform init
#   terraform apply -var-file=production.tfvars
terraform {
  required_version = ">= 1.6"
  required_providers {
    aws        = { source = "hashicorp/aws", version = ">= 5.60.0" }
    helm       = { source = "hashicorp/helm", version = ">= 3.0.0" }
    kubernetes = { source = "hashicorp/kubernetes", version = ">= 2.30.0" }
    random     = { source = "hashicorp/random", version = ">= 3.6.0" }
  }
}

variable "region" { type = string }
variable "cluster_name" { type = string }
variable "vpc_id" { type = string }
variable "private_subnet_ids" { type = list(string) }
variable "tenants" { type = list(string) }
variable "clickhouse_url" { type = string }
variable "otel_endpoint" {
  type    = string
  default = ""
}
variable "client_ca_pem" {
  description = "Root that issues game-server and console client certificates."
  type        = string
}
variable "rds_ca_pem" {
  description = "Amazon RDS CA bundle for the region (needed for SSL Mode=VerifyFull)."
  type        = string
}

provider "aws" {
  region = var.region
}

data "aws_eks_cluster" "this" {
  name = var.cluster_name
}

provider "kubernetes" {
  host                   = data.aws_eks_cluster.this.endpoint
  cluster_ca_certificate = base64decode(data.aws_eks_cluster.this.certificate_authority[0].data)
  exec {
    api_version = "client.authentication.k8s.io/v1beta1"
    command     = "aws"
    args        = ["eks", "get-token", "--cluster-name", var.cluster_name, "--region", var.region]
  }
}

provider "helm" {
  kubernetes = {
    host                   = data.aws_eks_cluster.this.endpoint
    cluster_ca_certificate = base64decode(data.aws_eks_cluster.this.certificate_authority[0].data)
    exec = {
      api_version = "client.authentication.k8s.io/v1beta1"
      command     = "aws"
      args        = ["eks", "get-token", "--cluster-name", var.cluster_name, "--region", var.region]
    }
  }
}

module "data" {
  source                    = "../../modules/aws-data"
  name                      = "certael-prod"
  vpc_id                    = var.vpc_id
  private_subnet_ids        = var.private_subnet_ids
  client_security_group_ids = [data.aws_eks_cluster.this.vpc_config[0].cluster_security_group_id]
}

module "certael" {
  source                     = "../../modules/certael-helm"
  chart                      = "${path.module}/../../../helm/certael"
  tenants                    = var.tenants
  postgres_connection_string = module.data.postgres_admin_connection_string
  redis_connection_string    = module.data.redis_connection_string
  clickhouse_url             = var.clickhouse_url
  otel_endpoint              = var.otel_endpoint
  extra_ca_certificates      = [var.client_ca_pem, var.rds_ca_pem]
  extra_values = [yamlencode({
    api = {
      service = {
        annotations = {
          "service.beta.kubernetes.io/aws-load-balancer-type"            = "external"
          "service.beta.kubernetes.io/aws-load-balancer-nlb-target-type" = "ip"
          "service.beta.kubernetes.io/aws-load-balancer-scheme"          = "internet-facing"
        }
      }
    }
    backup = {
      enabled = true
      s3      = { enabled = true, bucket = module.data.backup_bucket, region = var.region }
    }
    observability = {
      prometheusRule    = { enabled = true }
      grafanaDashboards = { enabled = true }
    }
  })]
}

output "api_service" {
  value = module.certael.api_service_name
}
