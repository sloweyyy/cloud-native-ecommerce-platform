#!/usr/bin/env python3
"""Fails when a database chart in deploy/helm and its manifest in deploy/k8s differ.

Both start the same database, so image, user, security settings, probes, resources and
volume must be the same. Needs helm and PyYAML. Run it from the root of the repository.
"""
import json
import subprocess
import sys

import yaml

MANIFESTS = {
    "catalogdb": "deploy/k8s/base/databases/catalogdb.yaml",
    "basketdb": "deploy/k8s/base/databases/basketdb.yaml",
    "discountdb": "deploy/k8s/base/databases/discountdb.yaml",
    "orderdb": "deploy/k8s/base/databases/orderdb.yaml",
    "rabbitmq": "deploy/k8s/base/messaging/rabbitmq.yaml",
    "elasticsearch": "deploy/k8s/components/logging/elasticsearch.yaml",
}
# The manifests read these from a Secret, the charts from values.yaml.
LOGIN = {
    "MONGO_INITDB_ROOT_USERNAME", "MONGO_INITDB_ROOT_PASSWORD",
    "POSTGRES_USER", "POSTGRES_PASSWORD", "MSSQL_SA_PASSWORD",
}


def comparable(text):
    """The Service ports and the StatefulSet spec, without the intended differences."""
    objects = {o["kind"]: o for o in yaml.safe_load_all(text) if o}
    spec = objects["StatefulSet"]["spec"]
    # Labels and the Istio annotation: the charts keep their own.
    spec["template"].pop("metadata")
    pod = spec["template"]["spec"]
    pod.pop("serviceAccountName", None)
    pod["volumes"] = sorted(pod.get("volumes") or [], key=lambda v: v["name"])
    for container in pod["containers"]:
        container.pop("envFrom", None)
        container["env"] = {
            e["name"]: e.get("value") for e in container.get("env") or [] if e["name"] not in LOGIN
        }
    return {"ports": objects["Service"]["spec"]["ports"], "spec": spec}


def differences(manifest, chart, path=""):
    if isinstance(manifest, dict) and isinstance(chart, dict):
        for key in sorted(manifest.keys() | chart.keys()):
            yield from differences(manifest.get(key), chart.get(key), f"{path}.{key}")
    elif isinstance(manifest, list) and isinstance(chart, list) and len(manifest) == len(chart):
        for index, (left, right) in enumerate(zip(manifest, chart)):
            yield from differences(left, right, f"{path}[{index}]")
    elif manifest != chart:
        yield f"{path}: manifest {json.dumps(manifest)}, chart {json.dumps(chart)}"


failed = False
for name, manifest in MANIFESTS.items():
    rendered = subprocess.run(
        ["helm", "template", f"eshopping-{name}", f"deploy/helm/{name}"],
        check=True, capture_output=True, text=True,
    ).stdout
    with open(manifest, encoding="utf-8") as file:
        found = list(differences(comparable(file.read()), comparable(rendered)))
    print(f"{'DIFFERENT' if found else 'same'}: deploy/helm/{name} and {manifest}")
    for line in found:
        failed = True
        print(f"  {line}")
sys.exit(failed)
