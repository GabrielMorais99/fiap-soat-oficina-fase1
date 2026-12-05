variable "nome_cluster" {
  description = "Nome do cluster kind."
  type        = string
  default     = "oficina"
}

variable "versao_kubernetes" {
  description = "Imagem do nó do kind, ex.: kindest/node:v1.34.0. Vazio usa a versão padrão do kind instalado."
  type        = string
  default     = null
}

variable "porta_api" {
  description = "Porta do host que encaminha para o NodePort 30080 da API."
  type        = number
  default     = 30080
}

variable "namespace" {
  description = "Namespace da aplicação."
  type        = string
  default     = "oficina"
}

variable "tamanho_volume_banco" {
  description = "Tamanho do volume persistente do PostgreSQL."
  type        = string
  default     = "2Gi"
}
