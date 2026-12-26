// Prices are set, charged and paid out in Egyptian pounds. For someone opening the
// site from another country, this writes about what each price is in their own
// money into the empty spans LocalPrice.razor leaves. The country is taken from
// the device's time zone, so all the server is asked for is a currency's rate.
(() => {
  'use strict';

  // Only currencies with one dependable rate. Syria, Sudan, Yemen and Lebanon have
  // several for the same money, so people there see pounds only, as Egypt does.
  const ZONES = {
    SAR: 'Asia/Riyadh', AED: 'Asia/Dubai', KWD: 'Asia/Kuwait', QAR: 'Asia/Qatar', BHD: 'Asia/Bahrain',
    OMR: 'Asia/Muscat', JOD: 'Asia/Amman', IQD: 'Asia/Baghdad',
    ILS: 'Asia/Jerusalem Asia/Tel_Aviv Asia/Gaza Asia/Hebron',
    LYD: 'Africa/Tripoli', TND: 'Africa/Tunis', DZD: 'Africa/Algiers', MAD: 'Africa/Casablanca Africa/El_Aaiun',
    MRU: 'Africa/Nouakchott', SOS: 'Africa/Mogadishu', DJF: 'Africa/Djibouti', KMF: 'Indian/Comoro',
    GBP: 'Europe/London Europe/Belfast',
    EUR: 'Europe/Paris Europe/Berlin Europe/Madrid Europe/Rome Europe/Amsterdam Europe/Brussels Europe/Vienna ' +
      'Europe/Dublin Europe/Lisbon Europe/Athens Europe/Helsinki Europe/Luxembourg Europe/Malta Europe/Nicosia ' +
      'Asia/Nicosia Europe/Bratislava Europe/Ljubljana Europe/Tallinn Europe/Riga Europe/Vilnius Europe/Zagreb Europe/Sofia',
    CHF: 'Europe/Zurich', SEK: 'Europe/Stockholm', NOK: 'Europe/Oslo', DKK: 'Europe/Copenhagen', PLN: 'Europe/Warsaw',
    CZK: 'Europe/Prague', HUF: 'Europe/Budapest', RON: 'Europe/Bucharest', UAH: 'Europe/Kyiv Europe/Kiev',
    RUB: 'Europe/Moscow', TRY: 'Europe/Istanbul Asia/Istanbul',
    USD: 'America/New_York America/Detroit America/Chicago America/Denver America/Boise America/Phoenix ' +
      'America/Los_Angeles America/Anchorage America/Indiana/Indianapolis America/Indianapolis Pacific/Honolulu',
    CAD: 'America/Toronto America/Montreal America/Vancouver America/Edmonton America/Winnipeg America/Halifax ' +
      'America/Regina America/St_Johns',
    AUD: 'Australia/Sydney Australia/Melbourne Australia/Brisbane Australia/Perth Australia/Adelaide ' +
      'Australia/Hobart Australia/Darwin Australia/Canberra',
    NZD: 'Pacific/Auckland', INR: 'Asia/Kolkata Asia/Calcutta', PKR: 'Asia/Karachi', BDT: 'Asia/Dhaka',
    CNY: 'Asia/Shanghai', HKD: 'Asia/Hong_Kong', JPY: 'Asia/Tokyo', KRW: 'Asia/Seoul', SGD: 'Asia/Singapore',
    MYR: 'Asia/Kuala_Lumpur', IDR: 'Asia/Jakarta', ZAR: 'Africa/Johannesburg', NGN: 'Africa/Lagos',
    KES: 'Africa/Nairobi', BRL: 'America/Sao_Paulo', MXN: 'America/Mexico_City',
    ARS: 'America/Argentina/Buenos_Aires America/Buenos_Aires'
  };

  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  const currency = Object.keys(ZONES).find(code => ZONES[code].split(' ').includes(zone));
  if (!currency) return;

  const h = document.documentElement;
  let rate = 0;
  let queued = false;

  function words(egp) {
    const value = egp * rate;
    const digits = value >= 100 ? 0 : 2;
    const options = { minimumFractionDigits: digits, maximumFractionDigits: digits };
    return h.lang === 'en'
      ? `about ${value.toLocaleString('en', options)} ${currency}`
      : `حوالي ${value.toLocaleString('ar-u-nu-latn', { ...options, style: 'currency', currency })}`;
  }

  function paint() {
    queued = false;
    const note = h.lang === 'en'
      ? 'Approximate. You pay in Egyptian pounds.'
      : 'سعر تقريبي. الدفع بالجنيه المصري.';
    for (const el of document.querySelectorAll('.cb-fx[data-egp]')) {
      const egp = Number(el.dataset.egp);
      const text = egp > 0 ? words(egp) : '';
      if (el.textContent !== text) el.textContent = text;
      if (el.title !== note) el.title = note;
    }
  }

  function queue() {
    if (queued) return;
    queued = true;
    requestAnimationFrame(paint);
  }

  // No rate, no change: every price still reads in pounds.
  fetch(`/api/exchange-rates/${currency}`)
    .then(response => response.status === 200 ? response.json() : null)
    .then(found => {
      if (!found) return;
      rate = found.rate;
      // Pages arrive and change without loading again; the language can switch too.
      new MutationObserver(queue).observe(h,
        { subtree: true, childList: true, attributes: true, attributeFilter: ['data-egp', 'lang'] });
      paint();
    })
    .catch(() => { });
})();
