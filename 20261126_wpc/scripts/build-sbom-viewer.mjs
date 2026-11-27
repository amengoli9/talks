import { existsSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../', import.meta.url));
const evidence = 'BabyLogLite/.artifacts/evidence';
const extraEvidence = '.artifacts/sbom-viewer-lite';
const read = path => readFileSync(resolve(root, path), 'utf8').replace(/^\uFEFF/, '');
const json = path => JSON.parse(read(path));
const exists = path => existsSync(resolve(root, path));

const variants = [
  { key: 'standard', label: 'Standard' },
  { key: 'chiseled', label: 'Chiseled' },
  { key: 'chiseled-extra', label: 'Chiseled Extra' }
];

function cycloneComponents(report) {
  return (report.components ?? []).map(component => {
    const identity = component.purl?.split(/[?#]/, 1)[0].replace(/@[^@/]*$/, '');
    const key = identity?.startsWith('pkg:nuget/') ? identity.toLowerCase() : identity;
    return {
      key,
      name: component.name,
      version: component.version ?? '',
      kind: component.purl?.split(/[/:]/)[1] ?? component.type
    };
  });
}

function auditFindings(log) {
  const severity = { low: 'LOW', moderate: 'MEDIUM', high: 'HIGH', critical: 'CRITICAL' };
  const findings = new Map();
  for (const match of log.matchAll(/Package '([^']+)' ([^\s]+) has a known (low|moderate|high|critical) severity vulnerability, (https:\/\/\S+)/gi)) {
    const [, name, installed, level, url] = match;
    const id = url.split('/').at(-1);
    findings.set(JSON.stringify([name, installed, id]), { name, installed, id, url, severity: severity[level.toLowerCase()] });
  }
  return [...findings.values()];
}

function loadRelease(version, demoFolder) {
  const folder = demoFolder ?? `${evidence}/${version}`;
  const extraFolder = `${extraEvidence}/${version}`;
  const documents = {};
  const inventories = {};
  function loadDocument(key, path) {
    const report = json(path);
    documents[key] = { filename: `babylog-lite-${version}-${path.split('/').at(-1)}`, report };
    return report;
  }
  const app = loadDocument('app', `${folder}/app.json`);
  if (app.metadata.component.version !== version) throw new Error(`Versione SBOM app inattesa: ${folder}`);
  inventories.app = { label: 'Applicazione · CycloneDX', components: cycloneComponents(app) };
  const images = [];
  let platform;
  let runtime;
  let ubuntu;
  let imageName;
  const imageVariants = demoFolder ? variants.filter(variant => variant.key === 'chiseled') : variants;
  for (const { key, label } of imageVariants) {
    const source = key === 'chiseled-extra' ? extraFolder : folder;
    if (key === 'chiseled-extra' && !exists(`${source}/merged-${key}.json`)) continue;
    const bom = loadDocument(key, `${source}/image-${key}.json`);
    const scan = demoFolder ? null : loadDocument(`scan-${key}`, `${source}/trivy-${key}.json`);
    const merged = loadDocument(`merged-${key}`, `${source}/merged-${key}.json`);
    const properties = bom.metadata.component.properties;
    const bomId = properties.find(property => property.name.endsWith(':ImageID'))?.value;
    const mergedId = merged.components.find(component => component.type === 'container')?.properties?.find(property => property.name.endsWith(':ImageID'))?.value;
    const tag = `babylog-lite:${version}-${key}`;
    imageName = bom.metadata.component.name;
    if (!bomId || mergedId !== bomId || merged.metadata.component.version !== version ||
        (scan && (scan.Metadata.ImageID !== bomId || scan.ArtifactName !== tag))) {
      throw new Error(`I report di ${imageName} devono riferirsi alla stessa immagine e release.`);
    }
    if (scan) {
      platform = `linux/${scan.Metadata.ImageConfig.architecture}`;
      runtime = scan.Metadata.ImageConfig.config.Env.find(value => value.startsWith('DOTNET_VERSION='))?.split('=')[1];
      ubuntu = scan.Metadata.OS.Name;
    }
    const components = cycloneComponents(bom);
    inventories[key] = { label: `${label} · CycloneDX`, components };
    const findings = (scan?.Results ?? []).flatMap(result => (result.Vulnerabilities ?? []).map(item => ({
      id: item.VulnerabilityID,
      name: item.PkgName,
      installed: item.InstalledVersion,
      fixed: item.FixedVersion ?? '',
      severity: item.Severity?.toUpperCase() ?? 'UNKNOWN',
      url: item.PrimaryURL ?? ''
    })));
    images.push({
      key, label, bytes: scan?.Metadata.Size ?? Number(properties.find(property => property.name.endsWith(':Size'))?.value),
      date: scan?.CreatedAt,
      components: components.filter(component => component.key), findings
    });
  }
  const auditPath = `${folder}/nuget-audit.log`;
  const auditLog = exists(auditPath) ? read(auditPath) : '';
  if (auditLog) documents.audit = { filename: `babylog-lite-${version}-nuget-audit.log`, text: auditLog };
  const context = demoFolder ? imageName :
    [runtime && `.NET ${runtime}`, ubuntu && `Ubuntu ${ubuntu}`, platform].filter(Boolean).join(' · ');
  return { version, context, documents, images, inventories, audit: auditFindings(auditLog) };
}

const [outputArgument, demoDirectory] = process.argv.slice(2);
if (outputArgument === '--sbom-dir' && !demoDirectory) {
  throw new Error('Indica la cartella con app.json, image-chiseled.json e merged-chiseled.json.');
}
const demoFolder = outputArgument === '--sbom-dir' ? resolve(demoDirectory) : null;
const releases = demoFolder
  ? [loadRelease(json(`${demoFolder}/app.json`).metadata.component.version, demoFolder)]
  : readdirSync(resolve(root, evidence), { withFileTypes: true })
    .filter(entry => entry.isDirectory() && /^\d+\.\d+\.\d+$/.test(entry.name))
    .map(entry => loadRelease(entry.name))
    .sort((a, b) => b.version.localeCompare(a.version, 'en', { numeric: true }));
if (!releases.length) throw new Error('Nessuna release BabyLogLite trovata.');
const template = read('security/sbom-viewer.html');
const output = demoFolder ? resolve(demoFolder, 'sbom-viewer.html') :
  resolve(root, outputArgument ?? '.artifacts/sbom-viewer.html');
writeFileSync(output, template.replace('<!-- SBOM_DATA -->', () => JSON.stringify(releases).replace(/</g, '\\u003c')));
console.log(output);
