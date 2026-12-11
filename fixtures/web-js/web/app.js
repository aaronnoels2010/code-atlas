// Fixture for the JavaScript call-site stub. Do not edit: line numbers are listed in README.md.
// fetch("/api/ignored-in-comment");
const note = 'fetch("/api/ignored-in-string")';

async function load(id, url) {
  await fetch("/api/orders");
  await fetch(`/api/orders/${id}`);
  await fetch("/api/orders", { method: "POST" });
  await axios.delete("/api/orders/" + id);
  await fetch("/api/missing");
  await fetch("/api/orders/new");
  await fetch(url);
}
