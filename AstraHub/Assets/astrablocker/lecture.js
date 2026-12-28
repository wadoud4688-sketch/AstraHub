// AstraBlocker — mode lecture (lancé depuis l'icône ou le clic droit, page principale).
// L'article est repéré, recopié avec des balises simples et montré par-dessus la page, qui n'est pas modifiée. Rien n'est téléchargé en
// plus de ses images, rien n'est envoyé. Seul ce que le site affiche est repris : un texte caché ou coupé pour les abonnés le reste.
// Relancé quand il est ouvert, il se ferme. Rend { ok }, { ferme } ou { ok: false }.
(() => {
  'use strict';
  if (window.__astraLecture) { window.__astraLecture(); return { ferme: true }; }

  // ───────── Trouver l'article ─────────
  const HORS = 'nav,aside,footer,form,dialog,script,style,noscript,template,button,select,textarea,input,canvas,object,embed,menu,[role=navigation],[role=complementary],[role=dialog],[role=banner],[role=contentinfo],[role=search],[role=menu],[aria-hidden=true],[hidden]';
  const BRUIT = /(?:^|[\s_-])(?:ads?|advert\w*|dfp|gpt|pub|publicites?|sponsor\w*|promo\w*|outbrain|taboola|share\w*|sharing|partage\w*|social\w*|related|recommend\w*|recirc\w*|newsletter|comments?|commentaires?|disqus|cookies?|consent|breadcrumbs?|paywall|piano|subscri\w*|tags|toolbar|navbox|editsection|mw-jump-link|toc|author-bio|read-more|lire-aussi|most-read|popular|trending|skip-link|sr-only|visually-hidden|screen-reader-text)(?=$|[\s_-])/i;
  const RENVOI = /^\s*(?:à lire(?: aussi| également)?|lire (?:aussi|également|la suite)|voir aussi|sur le même sujet|retrouvez aussi|read (?:also|more|next)|see also|related)\b/i;
  const net = (t) => t.replace(/\s+/g, ' ').trim();
  const long = (el) => net(el.textContent).length;
  const liens = (el) => [...el.querySelectorAll('a')].reduce((n, a) => n + long(a), 0);
  const nomDe = (el) => `${typeof el.className === 'string' ? el.className : ''} ${el.id || ''}`;
  const styles = new Map();
  const style = (el) => { let s = styles.get(el); if (!s) styles.set(el, s = getComputedStyle(el)); return s; };
  // Affiché : ni caché, ni flouté, ni au-delà du bas d'une boîte qui coupe son contenu (« la suite est réservée aux abonnés »).
  let coupe = false;
  const vus = new Map();
  const montre = (el) => {
    if (vus.has(el)) return vus.get(el);
    let ok = !el.checkVisibility || el.checkVisibility({ checkVisibilityCSS: true });
    if (ok && /blur\((?!0)/.test(style(el).filter)) ok = !(coupe = true);
    vus.set(el, ok);
    return ok;
  };
  const boites = (el) => { const l = []; for (let p = el; p && p !== document.body; p = p.parentElement) if (/hidden|clip/.test(style(p).overflowY) && p.scrollHeight > p.clientHeight + 40 && p.clientHeight > 40) l.push(p); return l; };
  const coupees = new Map();
  const coupePar = (el) => {
    const p = el.parentElement;
    if (!p) return false;
    if (!coupees.has(p)) coupees.set(p, boites(p));
    const haut = el.getBoundingClientRect();
    return coupees.get(p).some((b) => haut.height > 0 && haut.top >= b.getBoundingClientRect().bottom - 4);
  };

  const trouver = () => {
    const poids = new Map();
    let tout = 0;
    for (const el of document.body.querySelectorAll('p,pre,blockquote,li,dd,td,div,section')) {
      if (/^(DIV|SECTION|TD|LI)$/.test(el.tagName) && ![...el.childNodes].some((n) => n.nodeType === 3 && n.data.trim().length > 60)) continue; // seulement s'ils portent eux-mêmes du texte
      const n = long(el);
      if (n < 60 || el.closest(HORS) || !montre(el) || liens(el) > n * 0.5) continue;
      const l = [];
      let bruit = false;
      for (let p = el; p && p !== document.body; p = p.parentElement) { l.push(p); bruit ||= /^(?:.*[\s_-])?(?:comments?|commentaires?|disqus|cookies?|consent|related|newsletter)(?=$|[\s_-])/i.test(nomDe(p)) && p.tagName !== 'ARTICLE'; }
      if (bruit) continue;
      tout += n;
      for (const p of l) poids.set(p, (poids.get(p) || 0) + n);
    }
    if (tout < 500) return null;
    // Du plus grand au plus précis : on descend tant qu'un seul enfant porte presque tout le texte.
    let el = document.body;
    const vrai = [...document.querySelectorAll('[itemprop=articleBody],article,main,[role=main]')].filter((a) => (poids.get(a) || 0) > tout * 0.5).sort((a, b) => poids.get(b) - poids.get(a) || (a.contains(b) ? 1 : -1))[0];
    if (vrai) el = vrai;
    for (let suite = el; suite;) { el = suite; const n = poids.get(el) || tout; suite = [...el.children].find((c) => (poids.get(c) || 0) >= n * 0.85 && !/^(P|PRE|LI|TD|TR|BLOCKQUOTE)$/.test(c.tagName)); }
    // Une page d'accueil ou une liste : plusieurs textes courts, aucun qui domine.
    const cartes = [...el.querySelectorAll('article,[class*=card],[class*=teaser]')].map((a) => poids.get(a) || 0).filter((n) => n > 0);
    if (cartes.length >= 4 && Math.max(...cartes) < tout * 0.35 && cartes.reduce((a, b) => a + b, 0) > tout * 0.6) return null;
    return (poids.get(el) || tout) < 500 ? null : { el, poids: poids.get(el) || tout };
  };

  // ───────── Recopier, avec des balises simples ─────────
  const GARDE = new Set('H2 H3 H4 H5 H6 P UL OL LI BLOCKQUOTE EM I STRONG B S SUB SUP FIGURE FIGCAPTION TABLE THEAD TBODY TFOOT TR TH TD CAPTION HR BR DL DT DD ABBR CITE Q MARK KBD CODE SAMP VAR SMALL'.split(' '));
  const BLOC = /^(H[1-6]|P|UL|OL|BLOCKQUOTE|PRE|FIGURE|TABLE|HR|DL|DIV)$/;
  const creer = (nom, ...dedans) => { const e = document.createElement(nom); e.append(...dedans); return e; };
  const adresse = (u) => { try { const x = new URL(u, document.baseURI); return /^https?:$/.test(x.protocol) ? x.href : ''; } catch (_) { return ''; } };
  // La plus grande image utile parmi celles prévues par le site (1 600 points au plus), même pas encore chargée.
  const parmi = (srcset) => String(srcset || '').split(/,\s+/).map((x) => x.trim().split(/\s+/)).filter((x) => x[0] && !x[0].startsWith('data:'))
    .map(([u, t]) => ({ u, n: parseFloat(t) * (/x$/.test(t || '') ? 800 : 1) || 1 })).sort((a, b) => (a.n <= 1600) === (b.n <= 1600) ? (a.n <= 1600 ? b.n - a.n : a.n - b.n) : a.n <= 1600 ? -1 : 1)[0]?.u;
  const imageDe = (img) => {
    const d = img.dataset, r = img.getBoundingClientRect(), attente = !img.naturalWidth || /^data:/.test(img.currentSrc || img.src);
    if (!attente && !/math|tex/i.test(img.className) && (Math.max(img.naturalWidth, r.width) < 80 || Math.max(img.naturalHeight, r.height) < 50)) return null; // icône, point de suivi
    if (Number(img.getAttribute('width')) > 0 && Number(img.getAttribute('width')) <= 3) return null;
    const source = [...(img.closest('picture')?.querySelectorAll('source') || [])].map((s) => s.srcset || s.dataset.srcset).find(Boolean);
    const u = adresse(parmi(img.srcset || d.srcset || d.lazySrcset || source) || (attente && (d.src || d.lazySrc || d.original || d.url)) || (/^data:/.test(img.src) ? '' : img.currentSrc || img.src));
    if (!u) return null;
    const i = document.createElement('img');
    i.src = u;
    i.alt = img.alt || '';
    i.loading = 'lazy';
    i.decoding = 'async';
    return i;
  };
  const video = (u) => {
    const m = /(?:youtube(?:-nocookie)?\.com\/embed\/|youtu\.be\/)([\w-]{11})/.exec(u), v = /player\.vimeo\.com\/video\/(\d+)/.exec(u), k = /dailymotion\.com\/(?:embed\/video\/|player.*[?&]video=)(\w+)/.exec(u);
    const [nom, l] = m ? ['YouTube', `https://www.youtube.com/watch?v=${m[1]}`] : v ? ['Vimeo', `https://vimeo.com/${v[1]}`] : k ? ['Dailymotion', `https://www.dailymotion.com/video/${k[1]}`] : [];
    if (!l) return null;
    const a = creer('a', `▶ Vidéo ${nom} de l'article`);
    a.href = l;
    return creer('p', a);
  };
  // Le texte laissé seul entre deux blocs est remis dans des paragraphes.
  const ranger = (boite) => {
    let p = null;
    for (const n of [...boite.childNodes]) {
      if (n.nodeType === 1 && (BLOC.test(n.tagName) || n.tagName === 'IMG')) { p = null; continue; }
      if (!p) { if (!n.textContent.trim() && n.tagName !== 'BR') { n.remove(); continue; } p = creer('p'); n.before(p); }
      p.append(n);
    }
    return boite;
  };
  let entier = 1; // texte de l'article : un bloc qui en porte le tiers n'est jamais du bruit
  const copier = (n) => {
    if (n.nodeType === 3) return n.data ? document.createTextNode(n.data.replace(/\s+/g, ' ')) : null;
    if (n.nodeType !== 1) return null;
    const t = n.tagName.toUpperCase();
    if (t === 'BR' || t === 'HR') return creer(t);
    if (t === 'IFRAME') return video(adresse(n.src || n.dataset.src || ''));
    if (t === 'IMG') return imageDe(n);
    if (n.classList.contains('katex')) { const f = n.querySelector('annotation'); return f ? creer('code', f.textContent) : null; }
    if (n.matches(HORS) || /^(SVG|VIDEO|AUDIO|SOURCE|LINK|META|MAP|MATH)$/.test(t) || !montre(n)) return null;
    const taille = long(n);
    if (BRUIT.test(nomDe(n)) && taille < entier * 0.33) return null;
    const bloc = !/^inline|^contents/.test(style(n).display) || BLOC.test(t);
    if (bloc && taille && coupePar(n)) { coupe = true; return null; }
    if (bloc && taille < 700 && t !== 'LI' && !n.closest('table')) {
      const l = liens(n), nb = n.querySelectorAll('a').length;
      if (RENVOI.test(n.textContent) && l && taille < 300) return null;
      if (nb > 2 && l > taille * 0.75) return null; // menu, « sur le même sujet »
    }
    if (t === 'PRE') return creer('pre', n.innerText.replace(/\n+$/, ''));
    const dedans = [...n.childNodes].map(copier).filter(Boolean);
    if (t === 'A') {
      const u = adresse(n.getAttribute('href') || '');
      if (!u || dedans.some((x) => x.nodeType === 1 && BLOC.test(x.tagName)) || u.split('#')[0] === location.href.split('#')[0]) { const f = document.createDocumentFragment(); f.append(...dedans); return f; }
      const a = creer('a', ...dedans);
      a.href = u;
      a.rel = 'noopener';
      return a;
    }
    const nom = t === 'H1' ? 'H2' : t;
    if (GARDE.has(nom)) {
      const e = creer(nom, ...dedans);
      for (const k of ['colspan', 'rowspan']) if (n.hasAttribute(k)) e.setAttribute(k, n.getAttribute(k));
      if (t === 'OL' && n.start > 1) e.start = n.start;
      if (t === 'P' && [...e.children].some((x) => BLOC.test(x.tagName))) { const f = document.createDocumentFragment(); f.append(...ranger(e).childNodes); return f; }
      return e.textContent.trim() || e.querySelector('img,br,hr') || /^(TD|TH)$/.test(nom) ? e : null;
    }
    const f = document.createDocumentFragment();
    f.append(...dedans);
    return bloc ? ranger(f) : f;
  };

  // ───────── Titre, auteur, date, chapeau ─────────
  const meta = (...noms) => { for (const n of noms) { const v = document.querySelector(`meta[property="${n}"],meta[name="${n}"]`)?.content; if (v && v.trim()) return net(v); } return ''; };
  const fiches = () => {
    const l = [];
    const voir = (x, n) => { if (Array.isArray(x)) x.forEach((y) => voir(y, n)); else if (x && typeof x === 'object' && n < 4) { l.push(x); voir(x['@graph'], n + 1); } };
    for (const s of document.querySelectorAll('script[type="application/ld+json"]')) try { voir(JSON.parse(s.textContent), 0); } catch (_) { /* fiche illisible */ }
    return l.filter((x) => /Article|BlogPosting|Report/.test(String(x['@type'])));
  };
  const lire = () => {
    const quoi = trouver();
    if (!quoi) return null;
    entier = quoi.poids;
    const corps = ranger(creer('div', ...[...quoi.el.childNodes].map(copier).filter(Boolean)));
    const texte = net(corps.textContent);
    if (texte.length < 500) return null;
    const annonce = meta('og:title', 'twitter:title') || document.title, h1 = [...document.querySelectorAll('h1')].filter((h) => long(h) > 3 && !h.closest('nav,footer,aside') && montre(h));
    const proche = (h) => { const mots = net(h.textContent).toLowerCase().split(' '), a = annonce.toLowerCase(); return mots.filter((m) => a.includes(m)).length / mots.length; };
    const tete = h1.sort((a, b) => proche(b) - proche(a))[0], titre = tete && (proche(tete) > 0.5 || h1.length === 1) ? net(tete.textContent) : annonce;
    for (const h of corps.querySelectorAll('h2')) if (net(h.textContent) === titre) h.remove();
    // Entre le titre et le texte : chapeau et première image, souvent rangés à part.
    const debut = [];
    if (tete && !quoi.el.contains(tete) && tete.compareDocumentPosition(quoi.el) & 4) {
      let commun = tete;
      while (commun && !commun.contains(quoi.el)) commun = commun.parentElement;
      for (const x of (commun || document.body).querySelectorAll('p,h2,figure,img,[class*=chapo],[class*=standfirst],[class*=subtitle]')) {
        if (!(tete.compareDocumentPosition(x) & 4) || !(x.compareDocumentPosition(quoi.el) & 4) || quoi.el.contains(x) || x.contains(quoi.el) || x.closest(HORS) || debut.some((d) => d.de.contains(x))) continue;
        const image = /^(FIGURE|IMG)$/.test(x.tagName);
        if (image ? debut.some((d) => d.image) || corps.querySelector('img') === corps.firstElementChild?.querySelector('img') && corps.querySelector('img') || x.getBoundingClientRect().width < 250 : long(x) < 60 || debut.length > 4) continue;
        const c = copier(x);
        if (c) debut.push({ de: x, image, c: image ? c : creer('p', net(x.textContent)) });
      }
    }
    for (const d of debut.reverse()) { if (!d.image) { if (net(corps.textContent).includes(net(d.c.textContent))) continue; d.c.className = 'chapeau'; } corps.prepend(d.c); }
    // Restes de la mise en page : « Publicité », « Partager »…, et petits titres seuls à la toute fin.
    for (const x of corps.querySelectorAll('p,li,h3,h4')) if (/^(?:\s*(?:(?:passer la )?publicité|advertisement|réservé aux abonnés|article réservé aux abonnés|écouter|partager|commenter|copier le lien|share|listen)\s*)+$/i.test(x.textContent) && !x.querySelector('img')) x.remove();
    for (let x; (x = corps.lastElementChild) && /^(H\d|P|UL|HR)$/.test(x.tagName) && !x.querySelector('img') && !x.className && net(x.textContent).length < 60 && !/[.!?…»")]$/.test(net(x.textContent));) x.remove();
    const vues = new Set();
    for (const i of corps.querySelectorAll('img')) { const k = i.src.split('?')[0]; if (vues.has(k)) (i.closest('figure') || i).remove(); else vues.add(k); }
    const f = fiches(), qui = [f.map((x) => x.author).flat().find(Boolean)].map((a) => (typeof a === 'string' ? a : a && a.name))[0];
    const auteur = [qui, meta('author', 'article:author')].find((a) => typeof a === 'string' && a.length > 2 && a.length < 80 && !/^https?:/.test(a)) || '';
    const quand = new Date(f.map((x) => x.datePublished).find(Boolean) || meta('article:published_time', 'date') || document.querySelector('article time[datetime],main time[datetime]')?.dateTime || NaN);
    if (f.some((x) => /^false$/i.test(String(x.isAccessibleForFree)))) coupe = true;
    return {
      titre, corps, reserve: coupe, mots: texte.split(' ').length, auteur: net(auteur),
      date: isNaN(quand) ? '' : quand.toLocaleDateString('fr-FR', { day: 'numeric', month: 'long', year: 'numeric' }),
    };
  };

  const a = lire();
  if (!a) return { ok: false };

  // ───────── Affichage ─────────
  // Dans une fenêtre du navigateur (« dialog ») : au-dessus de tout, le reste de la page est au repos, Échap ferme.
  const hote = document.createElement('div'), r = hote.attachShadow({ mode: 'closed' });
  hote.setAttribute('data-astra-lecture', '');
  hote.style.cssText = 'all:initial!important';
  const feuille = new CSSStyleSheet();
  feuille.replaceSync(`
    dialog{all:unset;position:fixed;inset:0;display:block;box-sizing:border-box;overflow-y:auto;overscroll-behavior:contain;background:var(--fond);color:var(--texte);font:var(--taille)/1.65 var(--police);color-scheme:light;
      --fond:#fbfbfa;--texte:#22222a;--doux:#5c5b6b;--trait:#e0dfe8;--lien:#4a3dcb;--creux:#f0eff4}
    dialog::backdrop{background:none}
    dialog[data-theme=sepia]{--fond:#f6eedd;--texte:#3b3022;--doux:#6f604a;--trait:#e2d5ba;--lien:#7a4312;--creux:#ede2ca}
    dialog[data-theme=sombre]{--fond:#17161d;--texte:#dcdae6;--doux:#a3a1b4;--trait:#34323f;--lien:#b3a9ff;--creux:#23212c;color-scheme:dark}
    .barre{position:sticky;top:0;z-index:1;display:flex;flex-wrap:wrap;gap:6px;align-items:center;padding:8px 16px;background:var(--fond);border-bottom:1px solid var(--trait);font:13px/1.4 "Segoe UI",system-ui,sans-serif;color:var(--doux)}
    .barre span{flex:1;min-width:120px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
    button{all:unset;box-sizing:border-box;min-width:34px;padding:6px 10px;border-radius:7px;background:var(--creux);color:var(--texte);text-align:center;cursor:pointer}
    button:hover{outline:1px solid var(--doux)}
    button:focus-visible,a:focus-visible{outline:2px solid var(--lien);outline-offset:2px}
    button[data-act=fermer]{background:#5a4be0;color:#fff}
    main{display:block;box-sizing:border-box;max-width:var(--largeur);margin:0 auto;padding:36px 22px 96px;overflow-wrap:break-word}
    h1{font-size:1.75em;line-height:1.22;margin:0 0 .5em;text-wrap:balance}
    h2,h3,h4,h5,h6{line-height:1.3;margin:1.7em 0 .5em;font-size:1.12em} h2{font-size:1.32em}
    p,ul,ol,dl,blockquote,figure,pre,.table{margin:0 0 1.1em} li{margin:.3em 0} li p{margin:.3em 0}
    .infos,figcaption,small,.reserve{color:var(--doux);font:.76em/1.5 "Segoe UI",system-ui,sans-serif} .infos{margin:0 0 2.2em}
    .chapeau{font-size:1.08em;font-weight:600}
    .reserve{border-left:3px solid var(--lien);padding:6px 12px;margin-top:2em}
    a{color:var(--lien);text-underline-offset:2px}
    img{display:block;max-width:100%;height:auto;margin:1.2em auto;border-radius:6px} p img,li img,td img{display:inline-block;margin:0;vertical-align:middle}
    figure{margin:1.6em 0} figure img{margin:0 auto .5em} figcaption{text-align:center}
    blockquote{margin-left:0;padding-left:1em;border-left:3px solid var(--trait);color:var(--doux)}
    pre{overflow-x:auto;padding:12px 14px;border-radius:8px;background:var(--creux);font:.8em/1.5 Consolas,monospace;white-space:pre} code,kbd,samp{font:.86em Consolas,monospace;background:var(--creux);padding:.1em .3em;border-radius:4px}
    .table{overflow-x:auto} table{border-collapse:collapse;font-size:.85em} th,td{border:1px solid var(--trait);padding:6px 10px;text-align:left;vertical-align:top}
    hr{border:0;border-top:1px solid var(--trait);margin:2em 0}
    @media print{.barre{display:none}dialog{position:static;overflow:visible}}`);
  r.adoptedStyleSheets = [feuille];
  const d = document.createElement('dialog'), barre = creer('div'), main = creer('main');
  d.setAttribute('aria-label', 'Mode lecture');
  barre.className = 'barre';
  const bouton = (act, texte, titre) => { const b = creer('button', texte); b.dataset.act = act; b.title = titre; b.setAttribute('aria-label', titre); return b; };
  const temps = Math.max(1, Math.round(a.mots / 230));
  barre.append(creer('span', `${location.hostname.replace(/^www\./, '')} · ${temps} min de lecture`), bouton('moins', 'A−', 'Texte plus petit'), bouton('plus', 'A+', 'Texte plus grand'),
    bouton('police', 'Police', 'Changer de police'), bouton('largeur', '↔', 'Changer la largeur du texte'), bouton('theme', 'Thème', 'Clair, sépia ou sombre'), bouton('fermer', 'Fermer', 'Revenir à la page (Échap)'));
  for (const t of a.corps.querySelectorAll('table')) { const b = creer('div'); b.className = 'table'; t.before(b); b.append(t); }
  const infos = creer('p', [a.auteur, a.date].filter(Boolean).join(' · '));
  infos.className = 'infos';
  main.append(creer('h1', a.titre), infos, ...a.corps.childNodes);
  if (a.reserve) { const p = creer('p', 'Le site réserve une partie de cet article : seul le texte qu\'il affiche est repris ici.'); p.className = 'reserve'; main.append(p); }
  if (document.documentElement.lang) main.lang = document.documentElement.lang;
  main.dir = getComputedStyle(document.body).direction;
  d.append(barre, main);
  r.append(d);

  const THEMES = ['clair', 'sepia', 'sombre'], LARGEURS = [620, 760, 960], POLICES = ['Charter,"Iowan Old Style",Georgia,serif', '"Segoe UI",system-ui,sans-serif'];
  const g = { taille: 19, theme: matchMedia('(prefers-color-scheme: dark)').matches ? 'sombre' : 'clair', largeur: 1, police: 0 };
  const poser = () => {
    d.dataset.theme = g.theme;
    d.style.setProperty('--taille', g.taille + 'px');
    d.style.setProperty('--largeur', LARGEURS[g.largeur] + 'px');
    d.style.setProperty('--police', POLICES[g.police]);
  };
  const racine = document.documentElement, avant = [racine.style.getPropertyValue('overflow'), racine.style.getPropertyPriority('overflow')];
  const fermer = () => {
    if (!window.__astraLecture) return;
    window.__astraLecture = null;
    racine.style.setProperty('overflow', ...avant);
    if (!avant[0]) racine.style.removeProperty('overflow');
    removeEventListener('popstate', fermer);
    hote.remove();
  };
  window.__astraLecture = fermer;
  const FAIRE = {
    moins: () => { g.taille = Math.max(14, g.taille - 2); }, plus: () => { g.taille = Math.min(33, g.taille + 2); },
    police: () => { g.police = 1 - g.police; }, largeur: () => { g.largeur = (g.largeur + 1) % 3; }, theme: () => { g.theme = THEMES[(THEMES.indexOf(g.theme) + 1) % 3]; },
  };
  d.addEventListener('click', (e) => {
    const act = e.isTrusted && e.target.closest('button')?.dataset.act;
    if (act === 'fermer') fermer();
    else if (act) { FAIRE[act](); poser(); try { chrome.storage.local.set({ lecture: g }).catch(() => {}); } catch (_) { /* extension rechargée */ } }
  });
  d.addEventListener('close', fermer);
  // Les gestes faits ici ne regardent pas le site : ni raccourcis, ni « clic n'importe où ».
  for (const k of ['click', 'auxclick', 'mousedown', 'mouseup', 'pointerdown', 'pointerup', 'touchstart', 'touchend', 'keydown', 'keyup', 'keypress', 'wheel', 'copy']) hote.addEventListener(k, (e) => e.stopPropagation(), { passive: true });
  addEventListener('popstate', fermer);
  poser();
  racine.append(hote);
  racine.style.setProperty('overflow', 'hidden', 'important');
  d.showModal();
  d.focus({ preventScroll: true });
  try { chrome.storage.local.get('lecture').then(({ lecture: l }) => { if (l) { Object.assign(g, { taille: Math.min(33, Math.max(14, l.taille | 0 || 19)), theme: THEMES.includes(l.theme) ? l.theme : g.theme, largeur: l.largeur in LARGEURS ? l.largeur : 1, police: l.police ? 1 : 0 }); poser(); } }, () => {}); } catch (_) { /* extension rechargée */ }
  return { ok: true, titre: a.titre, mots: a.mots, reserve: a.reserve, images: main.querySelectorAll('img').length, texte: window.__astraBanc ? main.innerText : undefined };
})();
