{{- define "certael.name" -}}
{{- default .Chart.Name .Values.nameOverride | trunc 63 | trimSuffix "-" -}}
{{- end -}}

{{- define "certael.fullname" -}}
{{- if .Values.fullnameOverride -}}
{{- .Values.fullnameOverride | trunc 63 | trimSuffix "-" -}}
{{- else -}}
{{- $name := default .Chart.Name .Values.nameOverride -}}
{{- if contains $name .Release.Name -}}
{{- .Release.Name | trunc 63 | trimSuffix "-" -}}
{{- else -}}
{{- printf "%s-%s" .Release.Name $name | trunc 63 | trimSuffix "-" -}}
{{- end -}}
{{- end -}}
{{- end -}}

{{- define "certael.labels" -}}
helm.sh/chart: {{ printf "%s-%s" .Chart.Name .Chart.Version | replace "+" "_" }}
app.kubernetes.io/name: {{ include "certael.name" . }}
app.kubernetes.io/instance: {{ .Release.Name }}
app.kubernetes.io/version: {{ .Chart.AppVersion | quote }}
app.kubernetes.io/managed-by: {{ .Release.Service }}
app.kubernetes.io/part-of: certael
{{- end -}}

{{- define "certael.selector" -}}
app.kubernetes.io/name: {{ include "certael.name" .root }}
app.kubernetes.io/instance: {{ .root.Release.Name }}
app.kubernetes.io/component: {{ .component }}
{{- end -}}

{{- define "certael.image" -}}
{{- $digests := default dict .root.Values.global.imageDigests -}}
{{- if hasKey $digests .image -}}
  {{- $digest := index $digests .image -}}
  {{- if not (regexMatch "^sha256:[a-f0-9]{64}$" (toString $digest)) -}}
    {{- fail (printf "Invalid SHA-256 digest for %s" .image) -}}
  {{- end -}}
  {{- printf "%s/%s@%s" .root.Values.global.imageRegistry .image $digest -}}
{{- else -}}
  {{- $tag := default .root.Chart.AppVersion .root.Values.global.imageTag -}}
  {{- printf "%s/%s:%s" .root.Values.global.imageRegistry .image $tag -}}
{{- end -}}
{{- end -}}

{{- define "certael.serviceAccountName" -}}
{{- if .Values.serviceAccount.create -}}
{{- default (include "certael.fullname" .) .Values.serviceAccount.name -}}
{{- else -}}
{{- default "default" .Values.serviceAccount.name -}}
{{- end -}}
{{- end -}}

{{- define "certael.primaryTenant" -}}
{{- required "values.tenants must list at least one tenant" (first .Values.tenants) -}}
{{- end -}}

{{/* Environment shared by every .NET workload. */}}
{{- define "certael.commonEnv" -}}
- name: DOTNET_ENVIRONMENT
  value: {{ .Values.global.environment | quote }}
- name: ASPNETCORE_ENVIRONMENT
  value: {{ .Values.global.environment | quote }}
- name: DOTNET_gcServer
  value: "1"
{{- if .Values.otel.endpoint }}
- name: OTEL_EXPORTER_OTLP_ENDPOINT
  value: {{ .Values.otel.endpoint | quote }}
- name: OTEL_EXPORTER_OTLP_PROTOCOL
  value: {{ .Values.otel.protocol | quote }}
{{- end }}
{{- if .Values.trust.clientCaSecret }}
- name: SSL_CERT_FILE
  value: /run/certael/trust/ca-bundle.crt
{{- end }}
{{- end -}}

{{/* Usage: include "certael.connectionEnv" (dict "root" . "redis" true) */}}
{{- define "certael.connectionEnv" -}}
- name: ConnectionStrings__Postgres
  valueFrom:
    secretKeyRef:
      name: {{ .root.Values.connectionStrings.existingSecret }}
      key: postgres
{{- if .redis }}
- name: ConnectionStrings__Redis
  valueFrom:
    secretKeyRef:
      name: {{ .root.Values.connectionStrings.existingSecret }}
      key: redis
{{- end }}
{{- end -}}

{{- define "certael.tenantEnv" -}}
{{- $prefix := .prefix -}}
{{- range $index, $tenant := .root.Values.tenants }}
- name: {{ printf "%s__AuthorizedTenants__%d" $prefix $index }}
  value: {{ $tenant | quote }}
{{- end }}
{{- end -}}

{{/* Init container that builds a CA bundle including the client CA. */}}
{{- define "certael.trustInit" -}}
{{- if .Values.trust.clientCaSecret }}
- name: trust-bundle
  image: {{ .Values.trust.initImage }}
  command: ["/bin/sh", "-c", "cat /etc/ssl/certs/ca-certificates.crt /run/certael/client-ca/*.crt > /run/certael/trust/ca-bundle.crt"]
  securityContext:
    {{- toYaml .Values.containerSecurityContext | nindent 4 }}
  volumeMounts:
    - { name: client-ca, mountPath: /run/certael/client-ca, readOnly: true }
    - { name: trust, mountPath: /run/certael/trust }
{{- end }}
{{- end -}}

{{- define "certael.trustVolumes" -}}
- name: tmp
  emptyDir: {}
{{- if .Values.trust.clientCaSecret }}
- name: client-ca
  secret:
    secretName: {{ .Values.trust.clientCaSecret }}
- name: trust
  emptyDir: {}
{{- end }}
{{- end -}}

{{- define "certael.trustMounts" -}}
- { name: tmp, mountPath: /tmp }
{{- if .Values.trust.clientCaSecret }}
- { name: trust, mountPath: /run/certael/trust, readOnly: true }
{{- end }}
{{- end -}}

{{/* Flatten a nested map into ASP.NET configuration environment variables. */}}
{{- define "certael.flattenEnv" -}}
{{- $prefix := .prefix -}}
{{- range $key, $value := .values }}
{{- $name := ternary $key (printf "%s__%s" $prefix $key) (eq $prefix "") }}
{{- if kindIs "map" $value }}
{{- include "certael.flattenEnv" (dict "prefix" $name "values" $value) }}
{{- else if kindIs "slice" $value }}
{{- range $index, $item := $value }}
{{- if kindIs "map" $item }}
{{- include "certael.flattenEnv" (dict "prefix" (printf "%s__%d" $name $index) "values" $item) }}
{{- else }}
- name: {{ printf "%s__%d" $name $index }}
  value: {{ $item | toString | quote }}
{{- end }}
{{- end }}
{{- else }}
- name: {{ $name }}
  value: {{ $value | toString | quote }}
{{- end }}
{{- end }}
{{- end -}}
