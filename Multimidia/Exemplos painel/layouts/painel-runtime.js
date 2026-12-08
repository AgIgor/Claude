/*
  painel-runtime.js
  Runtime mínimo para os layouts do painel. Não depende de nada externo.

  O que ele faz:
  - Lê o <script type="text/x-dc" data-dc-script> da página e cria a classe
    Component (que estende DCLogic).
  - Liga o HTML dentro de <x-dc> aos valores de renderVals():
      {{caminho.do.valor}}        em textos e atributos
      data-bind-d="{{caminho}}"   preenche o atributo "d" (ou outro) do SVG
      <sc-for list="{{lista}}" as="item"> ... </sc-for>
      <sc-if value="{{condicao}}"> ... </sc-if>
      onClick="{{funcao}}", onPointerDown="{{funcao}}" etc.
  - Atualiza só o que mudou (não recria os elementos), então cliques e
    arrastes funcionam mesmo com a tela sendo atualizada o tempo todo.
  - Ajusta o layout ao tamanho da tela, mantendo a proporção.

  Opções pela URL:
    ?simular=false      desliga a simulação (qualquer "prop" pode ser passada)
    ?ajustar=nao        não escala o layout para caber na tela

  Para ligar dados reais: window.painel.componente é a instância do layout.
  Chame window.painel.atualizar() depois de mudar algo fora do setState.
*/
(function () {
  'use strict';

  var pendentes = new Set();
  var agendado = false;

  function agendar(comp) {
    pendentes.add(comp);
    if (agendado) return;
    agendado = true;
    requestAnimationFrame(function () {
      agendado = false;
      var lista = Array.from(pendentes);
      pendentes.clear();
      lista.forEach(function (c) { if (c.__render) c.__render(); });
    });
  }

  function DCLogic() {
    this.props = DCLogic.__props || {};
    this.state = {};
  }
  DCLogic.prototype.setState = function (parte) {
    if (typeof parte === 'function') parte = parte(this.state, this.props);
    this.state = Object.assign({}, this.state, parte);
    agendar(this);
  };
  DCLogic.prototype.forceUpdate = function () { agendar(this); };
  window.DCLogic = DCLogic;

  // ---------------------------------------------------------------- valores

  function buscar(vars, caminho) {
    caminho = caminho.trim();
    if (caminho === 'true') return true;
    if (caminho === 'false') return false;
    if (caminho === 'null') return null;
    if (caminho !== '' && !isNaN(Number(caminho))) return Number(caminho);
    var partes = caminho.split('.');
    var v = vars;
    for (var i = 0; i < partes.length; i++) {
      if (v === null || v === undefined) return undefined;
      v = v[partes[i]];
    }
    return v;
  }

  // "a {{x}} b" -> ['a ', {c:'x'}, ' b']
  function quebrar(texto) {
    var partes = [];
    var re = /\{\{([^}]*)\}\}/g;
    var ultimo = 0;
    var m;
    while ((m = re.exec(texto)) !== null) {
      if (m.index > ultimo) partes.push(texto.slice(ultimo, m.index));
      partes.push({ c: m[1] });
      ultimo = re.lastIndex;
    }
    if (ultimo < texto.length) partes.push(texto.slice(ultimo));
    return partes;
  }

  function montar(partes, vars) {
    var s = '';
    for (var i = 0; i < partes.length; i++) {
      var p = partes[i];
      if (typeof p === 'string') { s += p; continue; }
      var v = buscar(vars, p.c);
      s += (v === null || v === undefined) ? '' : String(v);
    }
    return s;
  }

  function soUmHole(texto) {
    var m = /^\s*\{\{([^}]*)\}\}\s*$/.exec(texto);
    return m ? m[1] : null;
  }

  // -------------------------------------------------------------- compilação

  // Percorre o DOM e devolve uma lista de "ligações"; cada uma sabe se
  // atualizar a partir de dono.vars.
  function compilar(no, dono, ligacoes) {
    if (no.nodeType === 3) {
      if (no.nodeValue.indexOf('{{') === -1) return;
      var partesTexto = quebrar(no.nodeValue);
      var ultimoTexto = null;
      ligacoes.push(function () {
        var s = montar(partesTexto, dono.vars);
        if (s !== ultimoTexto) { no.nodeValue = s; ultimoTexto = s; }
      });
      return;
    }
    if (no.nodeType !== 1) return;

    var tag = no.tagName.toLowerCase();
    if (tag === 'sc-for' || tag === 'sc-if') {
      compilarBloco(no, tag, dono, ligacoes);
      return;
    }
    if (tag === 'script' || tag === 'style' || tag === 'link') return;

    Array.from(no.attributes).forEach(function (attr) {
      var nome = attr.name;
      var valor = attr.value;
      if (valor.indexOf('{{') === -1) return;

      var caminho = soUmHole(valor);
      if (nome.slice(0, 2) === 'on' && caminho !== null) {
        no.removeAttribute(nome);
        no.addEventListener(nome.slice(2).toLowerCase(), function (e) {
          var fn = buscar(dono.vars, caminho);
          if (typeof fn === 'function') fn(e);
        });
        return;
      }

      // data-bind-d="{{x}}" vira d="..." (evita o navegador reclamar do
      // valor ainda não preenchido em atributos como o "d" do SVG)
      var alvo = nome;
      if (nome.slice(0, 10) === 'data-bind-') {
        alvo = nome.slice(10);
        no.removeAttribute(nome);
      }
      var partes = quebrar(valor);
      var ultimo = null;
      ligacoes.push(function () {
        var s = montar(partes, dono.vars);
        if (s !== ultimo) { no.setAttribute(alvo, s); ultimo = s; }
      });
    });

    Array.from(no.childNodes).forEach(function (filho) {
      compilar(filho, dono, ligacoes);
    });
  }

  function compilarBloco(no, tag, dono, ligacoes) {
    var caminho = soUmHole(no.getAttribute(tag === 'sc-for' ? 'list' : 'value') || '') || '';
    var nomeItem = no.getAttribute('as') || 'item';
    var molde = document.createDocumentFragment();
    while (no.firstChild) molde.appendChild(no.firstChild);
    var ancora = document.createComment(tag);
    no.parentNode.replaceChild(ancora, no);

    var instancias = [];

    function criar() {
      var frag = molde.cloneNode(true);
      var inst = { dono: { vars: null }, ligacoes: [], nos: Array.from(frag.childNodes) };
      inst.nos.forEach(function (n) { compilar(n, inst.dono, inst.ligacoes); });
      ancora.parentNode.insertBefore(frag, ancora);
      return inst;
    }

    function remover(inst) {
      inst.nos.forEach(function (n) { if (n.parentNode) n.parentNode.removeChild(n); });
    }

    ligacoes.push(function () {
      var valor = buscar(dono.vars, caminho);
      var itens;
      if (tag === 'sc-for') itens = Array.isArray(valor) ? valor : [];
      else itens = valor ? [null] : [];

      while (instancias.length > itens.length) remover(instancias.pop());
      while (instancias.length < itens.length) instancias.push(criar());

      for (var i = 0; i < itens.length; i++) {
        var vars = Object.create(dono.vars);
        if (tag === 'sc-for') { vars[nomeItem] = itens[i]; vars.$index = i; }
        instancias[i].dono.vars = vars;
        instancias[i].ligacoes.forEach(function (f) { f(); });
      }
    });
  }

  // ------------------------------------------------------------------ início

  function lerProps(script) {
    var props = {};
    var tamanho = { width: 1280, height: 720 };
    var decl = {};
    try { decl = JSON.parse(script.getAttribute('data-props') || '{}'); } catch (e) {}
    Object.keys(decl).forEach(function (k) {
      if (k === '$preview') { tamanho = decl[k]; return; }
      if (decl[k] && 'default' in decl[k]) props[k] = decl[k].default;
    });
    var q = new URLSearchParams(location.search);
    q.forEach(function (v, k) {
      if (!(k in props)) return;
      if (typeof props[k] === 'boolean') props[k] = !(v === 'false' || v === '0' || v === 'nao');
      else if (typeof props[k] === 'number') props[k] = Number(v);
      else props[k] = v;
    });
    return { props: props, tamanho: tamanho, ajustar: q.get('ajustar') !== 'nao' };
  }

  function ajustarTela(raiz, tamanho) {
    var css = document.createElement('style');
    css.textContent = 'html,body{margin:0;height:100%;background:#000;overflow:hidden}' +
      'x-dc{display:block;position:absolute;left:0;top:0;transform-origin:0 0}';
    document.head.appendChild(css);
    function aplicar() {
      var s = Math.min(window.innerWidth / tamanho.width, window.innerHeight / tamanho.height);
      var x = (window.innerWidth - tamanho.width * s) / 2;
      var y = (window.innerHeight - tamanho.height * s) / 2;
      raiz.style.width = tamanho.width + 'px';
      raiz.style.height = tamanho.height + 'px';
      raiz.style.transform = 'translate(' + x + 'px,' + y + 'px) scale(' + s + ')';
    }
    aplicar();
    window.addEventListener('resize', aplicar);
  }

  function iniciar() {
    var script = document.querySelector('script[data-dc-script]');
    var raiz = document.querySelector('x-dc');
    if (!script || !raiz) return;

    var cfg = lerProps(script);
    DCLogic.__props = cfg.props;

    var Classe = new Function('DCLogic', script.textContent + '\nreturn Component;')(DCLogic);
    var comp = new Classe();
    if (!comp.props) comp.props = cfg.props;

    var dono = { vars: {} };
    var ligacoes = [];
    Array.from(raiz.childNodes).forEach(function (n) { compilar(n, dono, ligacoes); });

    comp.__render = function () {
      dono.vars = comp.renderVals() || {};
      ligacoes.forEach(function (f) { f(); });
    };

    if (cfg.ajustar) ajustarTela(raiz, cfg.tamanho);
    comp.__render();
    if (typeof comp.componentDidMount === 'function') comp.componentDidMount();

    window.painel = {
      componente: comp,
      atualizar: function () { agendar(comp); }
    };
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', iniciar);
  else iniciar();
})();
