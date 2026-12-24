const STATUS_ORDER = ["Received", "Paid", "Packed", "Shipped"];
const RECENT_KEY = "sushi_recent_orders";

const PRODUCT_IMAGES = {
  "avocado maki": "/images/avocado-maki.jpg",
  "salmon roll": "/images/salmon-roll.jpg",
  "tuna nigiri": "/images/tuna-nigiri.jpg",
};

function getProductImage(name) {
  return PRODUCT_IMAGES[String(name || "").trim().toLowerCase()] || null;
}

const state = {
  products: [],
  cart: new Map(), // productId -> quantity
  activeOrder: null,
};

const $ = (id) => document.getElementById(id);
const fmtMoney = (n) => `$${Number(n).toFixed(2)}`;
const fmtTime = (iso) => new Date(iso).toLocaleString();

function getRecentOrders() {
  try {
    return JSON.parse(localStorage.getItem(RECENT_KEY) || "[]");
  } catch {
    return [];
  }
}

function saveRecentOrder(id) {
  const next = [id, ...getRecentOrders().filter((x) => x !== id)].slice(0, 5);
  localStorage.setItem(RECENT_KEY, JSON.stringify(next));
  renderRecentOrders();
}

function renderRecentOrders() {
  const recent = getRecentOrders();
  const bar = $("recent-orders");
  const list = $("recent-list");
  if (!recent.length) {
    bar.hidden = true;
    return;
  }
  bar.hidden = false;
  list.replaceChildren(
    ...recent.map((id) => {
      const btn = document.createElement("button");
      btn.type = "button";
      btn.className = "recent-chip";
      btn.title = id;
      btn.textContent = id.slice(0, 8);
      btn.addEventListener("click", () => {
        $("order-id-input").value = id;
        loadOrder(id);
      });
      return btn;
    })
  );
}

function showBanner(kind, message) {
  const el = $("feedback-banner");
  el.className = `banner ${kind}`;
  el.textContent = message;
  el.hidden = false;
}

function clearBanner() {
  $("feedback-banner").hidden = true;
}

async function readError(res) {
  try {
    const body = await res.json();
    if (body?.title || body?.detail) {
      return `${res.status} ${body.title ?? "Error"}${body.detail ? ` — ${body.detail}` : ""}`;
    }
  } catch {
    // ignore non-JSON body
  }
  return `HTTP ${res.status} ${res.statusText}`;
}

async function checkHealth() {
  const pill = $("health-pill");
  try {
    const res = await fetch("/health");
    if (!res.ok) throw new Error();
    const data = await res.json();
    pill.textContent = `API ${data.status ?? "ok"}`;
    pill.className = "health-pill ok";
  } catch {
    pill.textContent = "API unreachable";
    pill.className = "health-pill error";
  }
}

async function loadProducts() {
  const container = $("products-list");
  try {
    const res = await fetch("/products");
    if (!res.ok) throw new Error(await readError(res));
    state.products = await res.json();
    renderProducts();
  } catch (err) {
    container.innerHTML = `<p class="muted">Failed to load products: ${err.message}</p>`;
  }
}

function renderProducts() {
  const container = $("products-list");
  if (!state.products.length) {
    container.innerHTML = `<p class="muted">No products found.</p>`;
    return;
  }

  container.replaceChildren(
    ...state.products.map((product) => {
      const qty = state.cart.get(product.id) || 0;
      const row = document.createElement("div");
      row.className = "product-row";

      const left = document.createElement("div");
      left.className = "product-main";

      const imgSrc = getProductImage(product.name);
      if (imgSrc) {
        const img = document.createElement("img");
        img.className = "product-thumb";
        img.src = imgSrc;
        img.alt = product.name;
        img.loading = "lazy";
        left.append(img);
      }

      const info = document.createElement("div");
      const name = document.createElement("div");
      name.className = "product-name";
      name.textContent = product.name;
      const price = document.createElement("div");
      price.className = "product-price";
      price.textContent = `${fmtMoney(product.price)}${product.isAvailable ? "" : " · unavailable"}`;
      info.append(name, price);
      left.append(info);

      const ctrl = document.createElement("div");
      ctrl.className = "qty-control";
      const minus = document.createElement("button");
      minus.type = "button";
      minus.className = "qty-btn";
      minus.textContent = "−";
      minus.disabled = !product.isAvailable || qty === 0;
      minus.setAttribute("aria-label", `Remove one ${product.name}`);
      minus.addEventListener("click", () => updateCart(product.id, -1));

      const val = document.createElement("span");
      val.className = "qty-val";
      val.textContent = String(qty);

      const plus = document.createElement("button");
      plus.type = "button";
      plus.className = "qty-btn";
      plus.textContent = "+";
      plus.disabled = !product.isAvailable;
      plus.setAttribute("aria-label", `Add one ${product.name}`);
      plus.addEventListener("click", () => updateCart(product.id, 1));

      ctrl.append(minus, val, plus);
      row.append(left, ctrl);
      return row;
    })
  );
}

function updateCart(productId, delta) {
  const next = (state.cart.get(productId) || 0) + delta;
  if (next <= 0) state.cart.delete(productId);
  else state.cart.set(productId, next);
  renderProducts();
  renderCart();
}

function renderCart() {
  const list = $("cart-items");
  const totalEl = $("cart-total");
  const submitBtn = $("submit-order-btn");
  const clearBtn = $("clear-cart-btn");

  const entries = [...state.cart.entries()]
    .map(([id, qty]) => ({ product: state.products.find((p) => p.id === id), qty }))
    .filter((x) => x.product);

  if (!entries.length) {
    list.innerHTML = `<p class="muted">Add items from the menu to start an order.</p>`;
    totalEl.textContent = "$0.00";
    submitBtn.disabled = true;
    clearBtn.disabled = true;
    return;
  }

  let total = 0;
  list.replaceChildren(
    ...entries.map(({ product, qty }) => {
      const subtotal = product.price * qty;
      total += subtotal;
      const row = document.createElement("div");
      row.className = "cart-row";
      const left = document.createElement("span");
      left.textContent = `${qty}× ${product.name}`;
      const right = document.createElement("span");
      right.className = "mono";
      right.textContent = fmtMoney(subtotal);
      row.append(left, right);
      return row;
    })
  );

  totalEl.textContent = fmtMoney(total);
  submitBtn.disabled = false;
  clearBtn.disabled = false;
}

async function submitOrder() {
  const items = [...state.cart.entries()].map(([productId, quantity]) => ({ productId, quantity }));
  if (!items.length) return;

  const btn = $("submit-order-btn");
  btn.disabled = true;
  clearBanner();

  try {
    const res = await fetch("/orders", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ items }),
    });
    if (!res.ok) {
      showBanner("error", await readError(res));
      return;
    }
    const order = await res.json();
    state.cart.clear();
    renderProducts();
    renderCart();
    renderOrder(order);
    saveRecentOrder(order.id);
    $("order-id-input").value = order.id;
    showBanner("ok", `Order ${order.id.slice(0, 8)} created.`);
  } catch (err) {
    showBanner("error", `Request failed: ${err.message}`);
  } finally {
    btn.disabled = state.cart.size === 0;
  }
}

async function loadOrder(id, preserveBanner = false) {
  const trimmed = id.trim();
  if (!trimmed) return;
  if (!preserveBanner) clearBanner();

  try {
    const res = await fetch(`/orders/${encodeURIComponent(trimmed)}`);
    if (!res.ok) {
      showBanner("error", await readError(res));
      return;
    }
    const order = await res.json();
    renderOrder(order);
    saveRecentOrder(order.id);
  } catch (err) {
    showBanner("error", `Failed to load order: ${err.message}`);
  }
}

async function runTransition(action) {
  if (!state.activeOrder) return;
  const orderId = state.activeOrder.id;
  const key = $("idempotency-key-input").value.trim();
  const headers = {};
  if (key) headers["Idempotency-Key"] = key;

  try {
    const res = await fetch(`/orders/${encodeURIComponent(orderId)}/${action}`, {
      method: "POST",
      headers,
    });
    if (!res.ok) {
      showBanner("error", await readError(res));
      return;
    }
    const result = await res.json();
    if (result.replayed) {
      showBanner(
        "warn",
        `Replayed transition "${action}" (status: ${result.status}, event #${result.eventId}, replayed: true).`
      );
    } else {
      showBanner(
        "ok",
        `Transition "${action}" applied → ${result.status} (event #${result.eventId}).`
      );
    }
    await loadOrder(orderId, true);
  } catch (err) {
    showBanner("error", `Transition failed: ${err.message}`);
  }
}

function renderOrder(order) {
  state.activeOrder = order;
  $("order-empty").hidden = true;
  $("order-detail").hidden = false;

  $("detail-id").textContent = order.id;
  const statusEl = $("detail-status");
  statusEl.textContent = order.status;
  statusEl.className = `status-badge ${order.status}`;
  $("detail-total").textContent = fmtMoney(order.total);

  const currentIdx = STATUS_ORDER.indexOf(order.status);
  document.querySelectorAll(".stepper li").forEach((li) => {
    const stepIdx = STATUS_ORDER.indexOf(li.dataset.step);
    li.className = stepIdx < currentIdx ? "done" : stepIdx === currentIdx ? "current" : "";
  });

  $("detail-items").replaceChildren(
    ...order.items.map((item) => {
      const tr = document.createElement("tr");
      tr.innerHTML = `
        <td>${escapeHtml(item.productName)}</td>
        <td class="num">${item.quantity}</td>
        <td class="num">${fmtMoney(item.unitPrice)}</td>
        <td class="num">${fmtMoney(item.unitPrice * item.quantity)}</td>
      `;
      return tr;
    })
  );

  $("detail-events").replaceChildren(
    ...order.events.map((ev) => {
      const li = document.createElement("li");
      li.innerHTML = `
        <div class="event-top">
          <strong>${escapeHtml(ev.type)}</strong>
          <span class="event-time">${escapeHtml(fmtTime(ev.occurredAt))}</span>
        </div>
        <div class="event-detail">#${ev.id} · ${escapeHtml(ev.from)} → ${escapeHtml(ev.to)}</div>
      `;
      return li;
    })
  );
}

function escapeHtml(str) {
  return String(str)
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;");
}

// Wire events
$("refresh-products-btn").addEventListener("click", loadProducts);
$("clear-cart-btn").addEventListener("click", () => {
  state.cart.clear();
  renderProducts();
  renderCart();
});
$("submit-order-btn").addEventListener("click", submitOrder);

$("lookup-form").addEventListener("submit", (e) => {
  e.preventDefault();
  loadOrder($("order-id-input").value);
});

$("copy-id-btn").addEventListener("click", async () => {
  if (!state.activeOrder) return;
  try {
    await navigator.clipboard.writeText(state.activeOrder.id);
    showBanner("ok", "Order ID copied to clipboard.");
  } catch {
    showBanner("warn", "Could not access clipboard.");
  }
});

$("generate-key-btn").addEventListener("click", () => {
  const rand = crypto.randomUUID ? crypto.randomUUID().slice(0, 8) : Date.now().toString(36);
  $("idempotency-key-input").value = `key-${rand}`;
});

document.querySelectorAll("[data-action]").forEach((btn) => {
  btn.addEventListener("click", () => runTransition(btn.dataset.action));
});

// Boot
renderRecentOrders();
checkHealth();
loadProducts();
