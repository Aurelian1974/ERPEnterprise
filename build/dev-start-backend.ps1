#Requires -Version 7.4
# Backend-ul complet de dezvoltare: Erp.Host si Erp.Worker (contarea automata si ceilalti consumatori ai outbox-ului ruleaza in Worker).
# Seq local pentru jurnale si urme (optional; fara Docker doar avertizeaza).
& "$PSScriptRoot/dev-seq.ps1"
& "$PSScriptRoot/dev-services.ps1" -Action Start -Target Backend
& "$PSScriptRoot/dev-services.ps1" -Action Start -Target Worker
