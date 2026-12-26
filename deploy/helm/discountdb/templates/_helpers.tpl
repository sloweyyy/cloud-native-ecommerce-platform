{{/*
Expand the name of the chart.
*/}}
{{- define "discountdb.name" -}}
{{- default .Chart.Name .Values.nameOverride | trunc 63 | trimSuffix "-" }}
{{- end }}

{{/*
Create a default fully qualified app name.
We truncate at 63 chars because some Kubernetes name fields are limited to this (by the DNS naming spec).
If release name contains chart name it will be used as a full name.
*/}}
{{- define "discountdb.fullname" -}}
{{- if .Values.fullnameOverride }}
{{- .Values.fullnameOverride | trunc 63 | trimSuffix "-" }}
{{- else }}
{{- $name := default .Chart.Name .Values.nameOverride }}
{{- if contains $name .Release.Name }}
{{- .Release.Name | trunc 63 | trimSuffix "-" }}
{{- else }}
{{- printf "%s-%s" .Release.Name $name | trunc 63 | trimSuffix "-" }}
{{- end }}
{{- end }}
{{- end }}

{{/*
Create chart name and version as used by the chart label.
*/}}
{{- define "discountdb.chart" -}}
{{- printf "%s-%s" .Chart.Name .Chart.Version | replace "+" "_" | trunc 63 | trimSuffix "-" }}
{{- end }}

{{/*
Common labels
*/}}
{{- define "discountdb.labels" -}}
helm.sh/chart: {{ include "discountdb.chart" . }}
{{ include "discountdb.selectorLabels" . }}
{{- if .Chart.AppVersion }}
app.kubernetes.io/version: {{ .Chart.AppVersion | quote }}
{{- end }}
app.kubernetes.io/managed-by: {{ .Release.Service }}
{{- end }}

{{/*
Selector labels
*/}}
{{- define "discountdb.selectorLabels" -}}
app.kubernetes.io/name: {{ include "discountdb.name" . }}
app.kubernetes.io/instance: {{ .Release.Name }}
{{- end }}

{{/*
Create the name of the service account to use
*/}}
{{- define "discountdb.serviceAccountName" -}}
{{- if .Values.serviceAccount.create }}
{{- default (include "discountdb.fullname" .) .Values.serviceAccount.name }}
{{- else }}
{{- default "default" .Values.serviceAccount.name }}
{{- end }}
{{- end }}

{{/*
Older versions of this chart had a Deployment without a volume. Helm would delete it, and the
data with it. So stop until the user has saved the data and deleted the Deployment.
*/}}
{{- define "discountdb.stopOnOldDeployment" -}}
{{- $name := include "discountdb.fullname" . }}
{{- if lookup "apps/v1" "Deployment" .Release.Namespace $name }}
{{- fail (printf "\n\nNothing was changed. The Deployment %s has no volume, and this version replaces it: ALL ITS DATA WOULD BE LOST.\n1. Save the data: deploy/README.md, \"Upgrade a database from a chart without a volume\".\n2. Delete it: kubectl delete deployment %s --namespace %s\n3. Run the same helm command again.\n" $name $name .Release.Namespace) }}
{{- end }}
{{- end }}
