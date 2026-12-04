variable "location" {
  description = "Azure region for the demo."
  type        = string
  default     = "uksouth"
}

variable "environment" {
  description = "Environment suffix used in resource names."
  type        = string
  default     = "demo"
}

variable "name_prefix" {
  description = "Project prefix used in resource names."
  type        = string
  default     = "meter-watch"
}

variable "owner" {
  description = "Owner tag value."
  type        = string
  default     = "koate"
}

variable "image_tag" {
  description = "Container image tag to deploy. CI passes the commit SHA."
  type        = string
  default     = "latest"
}

variable "postgres_admin_login" {
  description = "PostgreSQL administrator login."
  type        = string
  default     = "mwadmin"
}

variable "postgres_runtime_login" {
  description = "Least-privilege runtime PostgreSQL login."
  type        = string
  default     = "meterwatch_app"

  validation {
    condition     = can(regex("^[a-z_][a-z0-9_]*$", var.postgres_runtime_login))
    error_message = "postgres_runtime_login must contain only lowercase letters, digits and underscores."
  }
}

variable "postgres_sku_name" {
  description = "PostgreSQL Flexible Server SKU. B1ms keeps the demo cheap."
  type        = string
  default     = "B_Standard_B1ms"
}

variable "postgres_storage_mb" {
  description = "PostgreSQL storage in MB."
  type        = number
  default     = 32768
}

variable "writes_enabled" {
  description = "Enable the write API on the public demo. Keep false."
  type        = bool
  default     = false

  validation {
    condition     = var.writes_enabled == false
    error_message = "The public demo must stay read-only. Enable writes only in a local or private environment."
  }
}

variable "api_min_replicas" {
  description = "Minimum API replicas. Zero scales to zero when idle."
  type        = number
  default     = 0
}

variable "api_max_replicas" {
  description = "Maximum API replicas."
  type        = number
  default     = 2
}

variable "web_min_replicas" {
  description = "Minimum web replicas."
  type        = number
  default     = 0
}

variable "web_max_replicas" {
  description = "Maximum web replicas."
  type        = number
  default     = 1
}

variable "budget_amount" {
  description = "Monthly budget amount for the demo resource group, in billing currency."
  type        = number
  default     = 20
}

variable "budget_contact_email" {
  description = "Email for budget alerts. The budget is skipped when empty."
  type        = string
  default     = ""
}

variable "alert_email" {
  description = "Email for operational alerts. Falls back to budget_contact_email when empty."
  type        = string
  default     = ""
}

variable "teardown_hours" {
  description = "Hours after deployment before the demo resource group is deleted."
  type        = number
  default     = 48

  validation {
    condition     = var.teardown_hours >= 1 && var.teardown_hours <= 168
    error_message = "teardown_hours must be between 1 and 168."
  }
}

variable "teardown_at" {
  description = "Optional fixed UTC RFC3339 teardown time. Empty computes deploy + teardown_hours."
  type        = string
  default     = ""
}

variable "anomaly_threshold_percent" {
  description = "Percentage above the trailing three-period average that flags a meter."
  type        = number
  default     = 20

  validation {
    condition     = var.anomaly_threshold_percent > 0 && var.anomaly_threshold_percent < 500
    error_message = "anomaly_threshold_percent must be between 1 and 499."
  }
}

variable "state_resource_group_name" {
  description = "Resource group that holds Terraform state and the teardown Automation account."
  type        = string
  default     = "rg-meter-watch-tfstate"
}

variable "investigator_service_key" {
  description = "Optional Investigator service identity for the MCP gateway. Empty disables it; 32+ characters when set."
  type        = string
  sensitive   = true
  default     = ""

  validation {
    condition     = var.investigator_service_key == "" || length(var.investigator_service_key) >= 32
    error_message = "investigator_service_key must be empty or at least 32 characters."
  }
}