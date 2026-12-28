// Signe ce qui part d'AstraHub vers les utilisateurs : les réparations d'AstraBlocker (astrablocker/reparations.json) et les
// mises à jour d'AstraHub. Sans signature, l'extension ignore les unes et AstraHub refuse les autres.
//   node signer.cjs creer                crée la clé, une seule fois
//   node signer.cjs signer <fichier>     vérifie le contenu, passe au numéro suivant et signe
//   node signer.cjs verifier <fichier>   dit si l'extension l'accepterait
//   node signer.cjs maj <setup.exe>      signe un setup construit sur cet ordinateur (tools/Preparer-Version.ps1) : <setup.exe>.sig
// Ne jamais signer un setup retéléchargé de GitHub : la signature dirait qu'il est de l'auteur sans que rien ne le prouve.
// La clé privée reste sur cet ordinateur, hors du dépôt, chiffrée par Windows pour ce compte (DPAPI) : copiée ailleurs, elle ne
// s'ouvre pas. Perdue sans copie de secours (tools/Sauver-Cle.ps1), les AstraHub déjà installés refuseraient toute mise à jour. Ce
// programme ne publie rien.
'use strict';
const fs = require('node:fs'), path = require('node:path'), vm = require('node:vm');
const { spawnSync } = require('node:child_process');
const { generateKeyPairSync, createPrivateKey, createPublicKey, createHash, sign, verify } = require('node:crypto');
const EXTENSION = path.join(__dirname, '../../AstraHub/Assets/astrablocker');
const CLE = process.env.ASTRA_CLE || 'C:\\AstraHub\\cle-reparations\\cle-privee.dpapi';
const arret = (t) => { console.error(t); process.exit(1); };
// Exactement le code de l'extension : ce qui est accepté ici l'est là-bas.
const regles = () => {
  const c = vm.createContext({ TextEncoder, atob, crypto: globalThis.crypto });
  vm.runInContext(`${fs.readFileSync(path.join(EXTENSION, 'reparations.js'), 'utf8')};globalThis.X={validerReparations,signataire,aSigner,canonique,CLES_REPARATIONS}`, c);
  return c.X;
};
// Le secret passe par l'entrée du programme, jamais par sa ligne de commande.
const dpapi = (sens, b64) => {
  const code = `$ErrorActionPreference='Stop';Add-Type -AssemblyName System.Security;$d=[Convert]::FromBase64String([Console]::In.ReadLine());$e=[Text.Encoding]::UTF8.GetBytes('AstraBlocker reparations');[Convert]::ToBase64String([Security.Cryptography.ProtectedData]::${sens}($d,$e,'CurrentUser'))`;
  const r = spawnSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command', code], { input: b64 + '\n', encoding: 'utf8', windowsHide: true });
  const s = (r.stdout || '').trim();
  if (r.status !== 0 || !s) arret(sens === 'Protect' ? 'Windows n\'a pas pu chiffrer la clé.' : 'La clé ne s\'ouvre pas : elle appartient à un autre compte ou à un autre ordinateur.');
  return s;
};
const publique = (cle) => {
  const { x, y } = createPublicKey(cle).export({ format: 'jwk' });
  return { id: createHash('sha256').update(`${x}.${y}`).digest('hex').slice(0, 8), x, y };
};
const lire = (f) => { try { return JSON.parse(fs.readFileSync(f, 'utf8').replace(/^\uFEFF/, '')); } catch (e) { return arret(`Fichier illisible : ${e.message}`); } };
const version = () => JSON.parse(fs.readFileSync(path.join(EXTENSION, 'manifest.json'), 'utf8')).version;

const ouvrir = () => {
  if (!fs.existsSync(CLE)) arret(`Clé introuvable (${CLE}).`);
  return createPrivateKey({ key: Buffer.from(dpapi('Unprotect', fs.readFileSync(CLE, 'utf8').trim()), 'base64'), format: 'der', type: 'pkcs8' });
};
const signerMaj = (setup) => {
  const racine = path.join(__dirname, '../..'), nom = path.basename(setup);
  const version = (/^AstraHub-Setup-([0-9]{1,4}\.[0-9]{1,4}(?:\.[0-9]{1,4})?)\.exe$/.exec(nom) || [])[1];
  if (!version || !fs.existsSync(setup)) arret('Donnez le setup : AstraHub-Setup-<version>.exe.');
  const attendue = (/<InformationalVersion>([^<]+)</.exec(fs.readFileSync(path.join(racine, 'AstraHub/AstraHub.csproj'), 'utf8')) || [])[1];
  if (version !== attendue) arret(`Ce setup est en ${version}, le projet en ${attendue}.`);
  const code = fs.readFileSync(path.join(racine, 'AstraHub/Services/UpdateSignature.cs'), 'utf8');
  const secret = ouvrir(), pub = publique(secret);
  if (!code.includes(`new("${pub.id}", "${pub.x}", "${pub.y}")`)) arret('Cette clé n\'est pas connue d\'AstraHub : ajoutez sa partie publique à UpdateSignature.cs.');
  const exe = fs.readFileSync(setup), sha256 = createHash('sha256').update(exe).digest('hex');
  const texte = Buffer.from(`AstraHub/maj/1\n${version}\n${exe.length}\n${sha256}`); // le même que UpdateSignature.Message
  const sig = sign('sha256', texte, { key: secret, dsaEncoding: 'ieee-p1363' });
  if (!verify('sha256', texte, { key: createPublicKey(secret), dsaEncoding: 'ieee-p1363' }, sig)) arret('La signature produite ne se vérifie pas : rien n\'est écrit.');
  fs.writeFileSync(`${setup}.sig`, `${JSON.stringify({ v: 1, version, taille: exe.length, sha256, sig: sig.toString('base64url') }, null, 2)}\n`);
  console.log(`${nom} signé (${sha256.slice(0, 12)}…). Rien n'est publié.`);
};

(async () => {
  const [quoi, fichier] = process.argv.slice(2);
  if (quoi === 'creer') {
    if (fs.existsSync(CLE)) arret('Une clé existe déjà : elle n\'est jamais remplacée. Déplacez-la d\'abord si c\'est voulu.');
    const { privateKey } = generateKeyPairSync('ec', { namedCurve: 'P-256' });
    const coffre = dpapi('Protect', privateKey.export({ format: 'der', type: 'pkcs8' }).toString('base64'));
    fs.mkdirSync(path.dirname(CLE), { recursive: true });
    fs.writeFileSync(CLE, coffre, { flag: 'wx' });
    const p = publique(privateKey);
    console.log(`Clé créée. Partie publique, à mettre dans CLES_REPARATIONS (reparations.js) :\n{ id: '${p.id}', x: '${p.x}', y: '${p.y}' }`);
    return;
  }
  if (quoi === 'maj' && fichier) { signerMaj(fichier); return; }
  if (!['signer', 'verifier'].includes(quoi) || !fichier) arret('Usage : signer.cjs creer | signer <fichier> | verifier <fichier> | maj <setup.exe>');
  const X = regles(), doc = lire(fichier);
  if (quoi === 'verifier') {
    const cle = await X.signataire(doc), bon = !!X.validerReparations(doc, version());
    console.log(cle ? `Signature bonne (clé ${cle}), numéro ${doc.n}.` : 'Pas de signature valable : l\'extension ignore ce fichier.', bon ? '' : `Contenu refusé par la version ${version()}.`);
    process.exit(cle && bon ? 0 : 1);
  }
  const { sig, ...contenu } = doc;
  const garde = X.validerReparations(contenu, contenu.max || contenu.min || version());
  if (!garde) arret('Contenu refusé par l\'extension : format, « min » ou « max ».');
  // Ce que l'extension jetterait en silence est presque toujours une faute de frappe : mieux vaut le savoir avant.
  const manque = [];
  const comparer = (a, b, ou) => {
    if (Array.isArray(a)) for (const x of a) { if (!(b || []).includes(x)) manque.push(`${ou} : ${JSON.stringify(x)}`); }
    else if (a && typeof a === 'object') for (const k of Object.keys(a)) comparer(a[k], b && b[k], ou ? `${ou}.${k}` : k);
    else if (b === undefined) manque.push(ou);
  };
  const { v, min, max, n, ...corps } = contenu;
  comparer(corps, garde, '');
  if (manque.length) arret(`Rien n'est signé, l'extension jetterait :\n  ${manque.join('\n  ')}`);
  if (!Number.isSafeInteger(n) || n < 1) arret('« n » doit être un entier à partir de 1.');
  // Déjà signé tel quel : même numéro. Sinon le suivant, pour que l'ancien fichier ne puisse plus être remis en ligne.
  if (await X.signataire(doc)) { console.log(`Déjà signé, numéro ${n}. Rien à faire.`); return; }
  const secret = ouvrir();
  if (!X.CLES_REPARATIONS.some((c) => c.id === publique(secret).id)) arret('Cette clé n\'est pas connue de l\'extension : ajoutez sa partie publique à CLES_REPARATIONS.');
  const suivant = { ...contenu, n: n + 1 };
  suivant.sig = sign('sha256', X.aSigner(suivant), { key: secret, dsaEncoding: 'ieee-p1363' }).toString('base64url');
  if (!await X.signataire(suivant)) arret('La signature produite ne se vérifie pas : rien n\'est écrit.');
  const tmp = `${fichier}.tmp`;
  fs.writeFileSync(tmp, `${JSON.stringify(suivant, null, 2)}\n`);
  fs.renameSync(tmp, fichier);
  console.log(`Signé, numéro ${suivant.n}. Rien n'est publié.`);
})().catch((e) => arret(e.message));
