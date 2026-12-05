# Cluster Kubernetes local com kind (Kubernetes dentro do Docker).
resource "kind_cluster" "oficina" {
  name           = var.nome_cluster
  node_image     = var.versao_kubernetes
  wait_for_ready = true

  kind_config {
    kind        = "Cluster"
    api_version = "kind.x-k8s.io/v1alpha4"

    node {
      role = "control-plane"

      # Expõe o NodePort da API no host: http://localhost:30080
      extra_port_mappings {
        container_port = 30080
        host_port      = var.porta_api
      }
    }
  }
}

# O metrics-server fornece o consumo de CPU e memória que o HPA usa para escalar.
# No kind o kubelet usa certificado autoassinado, por isso --kubelet-insecure-tls.
resource "helm_release" "metrics_server" {
  name       = "metrics-server"
  repository = "https://kubernetes-sigs.github.io/metrics-server/"
  chart      = "metrics-server"
  version    = "3.13.0"
  namespace  = "kube-system"

  set = [
    {
      name  = "args[0]"
      value = "--kubelet-insecure-tls"
    }
  ]
}

resource "kubernetes_namespace_v1" "oficina" {
  metadata {
    name = var.namespace
    labels = {
      "app.kubernetes.io/part-of" = "oficina"
    }
  }
}
