const form = document.querySelector('#feeding-form');
const quantity = document.querySelector('#milliliters');
const submit = form.querySelector('button[type="submit"]');
const refresh = document.querySelector('#refresh');
const formStatus = document.querySelector('#form-status');
const listStatus = document.querySelector('#list-status');
const list = document.querySelector('#feedings');
const rowTemplate = document.querySelector('#feeding-row');
const amountFormat = new Intl.NumberFormat('it-IT', { style: 'unit', unit: 'milliliter' });
const dateFormat = new Intl.DateTimeFormat('it-IT', { dateStyle: 'medium', timeStyle: 'short' });

function setStatus(element, message, error = false) {
  element.textContent = message;
  element.classList.toggle('error', error);
}

function setBusy(busy) {
  submit.disabled = busy;
  refresh.disabled = busy;
}

async function loadFeedings() {
  setStatus(listStatus, 'Caricamento…');

  try {
    const response = await fetch('/feedings', { cache: 'no-store' });
    if (!response.ok) throw new Error();
    const feedings = await response.json();
    const rows = feedings.map(feeding => {
      const row = rowTemplate.content.firstElementChild.cloneNode(true);
      row.querySelector('strong').textContent = amountFormat.format(feeding.milliliters);
      const time = row.querySelector('time');
      time.dateTime = feeding.recordedAt;
      time.textContent = dateFormat.format(new Date(feeding.recordedAt));
      return row;
    });
    list.replaceChildren(...rows);
    list.hidden = rows.length === 0;
    setStatus(listStatus, rows.length ? '' : 'Nessuna poppata registrata.');
  } catch {
    setStatus(listStatus, 'Impossibile aggiornare le poppate. Riprova con Aggiorna.', true);
  }
}

async function refreshFeedings() {
  setBusy(true);
  await loadFeedings();
  setBusy(false);
}

form.addEventListener('submit', async event => {
  event.preventDefault();
  if (submit.disabled) return;
  setBusy(true);
  setStatus(formStatus, 'Salvataggio…');
  const milliliters = quantity.valueAsNumber;

  try {
    const response = await fetch('/feedings', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ milliliters })
    });

    if (response.status === 400) {
      const problem = await response.json();
      setStatus(formStatus, problem.errors?.milliliters?.[0] ?? 'Controlla la quantità inserita.', true);
      return;
    }
    if (!response.ok) throw new Error();

    form.reset();
    setStatus(formStatus, `Poppata da ${amountFormat.format(milliliters)} registrata.`);
    await loadFeedings();
  } catch {
    setStatus(formStatus, 'Salvataggio non confermato. Aggiorna il registro prima di riprovare.', true);
  } finally {
    setBusy(false);
  }
});

refresh.addEventListener('click', refreshFeedings);
refreshFeedings();
