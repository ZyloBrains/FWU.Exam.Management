// Readiness audit: part of the load-test kit (see README.md).
// k6 workload for FWU Exam Management against the SYNTHETIC load-test database only.
//
//   k6 run -e VUS=500 -e RAMP=90s -e HOLD=4m -e LT_PASSWORD=... fwu-load.js          mixed browsing (default)
//   k6 run -e MODE=login -e RATE=20 -e HOLD=2m -e LT_PASSWORD=... fwu-load.js        sign-in storm, RATE new sign-ins per second
//
// "VUS concurrent active users" means VUS signed-in people who each open a page every
// 2 to 6 seconds (about one page per 4 seconds each). 90% are students, 10% are staff.
import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter, Rate, Trend } from 'k6/metrics';
import exec from 'k6/execution';

const BASE = __ENV.BASE || 'https://localhost:7443';
const PASSWORD = __ENV.LT_PASSWORD;
const MODE = __ENV.MODE || 'mixed';
const VUS = parseInt(__ENV.VUS || '100', 10);
const RATE = parseInt(__ENV.RATE || '10', 10);
const RAMP = __ENV.RAMP || '1m';
const HOLD = __ENV.HOLD || '3m';
const STUDENTS = parseInt(__ENV.STUDENTS || '60000', 10);
// Requests are tagged 'ramp' while users are still arriving and signing in, and 'hold' once
// everyone is in, so the steady state can be read separately from the sign-in rush.
const toMs = (d) => { const m = /^(\d+)(ms|s|m)$/.exec(d); return m ? parseInt(m[1], 10) * (m[2] === 'm' ? 60000 : m[2] === 's' ? 1000 : 1) : 0; };
const RAMP_MS = toMs(RAMP);
const phase = () => (MODE === 'login' || exec.instance.currentTestRunDuration >= RAMP_MS ? 'hold' : 'ramp');
const COLLEGES = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20];
const T = '/tenant/OCE';

const loginOk = new Rate('login_ok');
const loginTime = new Trend('login_duration', true);
const pageErrors = new Counter('page_errors');
const throttled = new Counter('http_429');
const serverErrors = new Counter('http_5xx');
const timeouts = new Counter('request_timeouts');

// Staff are 10% of the users up to 100 people: the number of staff does not grow with the number of students.
const staffTarget = Math.min(100, Math.max(1, Math.round(VUS * 0.1)));
const studentTarget = Math.max(1, VUS - staffTarget);
const ramp = (target) => [{ duration: RAMP, target }, { duration: HOLD, target }, { duration: '10s', target: 0 }];

export const options = MODE === 'login'
  ? {
      insecureSkipTLSVerify: true,
      noCookiesReset: true,   // a signed-in user stays signed in between page views
      scenarios: {
        logins: { executor: 'constant-arrival-rate', rate: RATE, timeUnit: '1s', duration: HOLD, preAllocatedVUs: Math.min(RATE * 10, 2000), maxVUs: Math.min(RATE * 40, 6000), exec: 'loginOnly' },
      },
      summaryTrendStats: ['avg', 'min', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
    }
  : {
      insecureSkipTLSVerify: true,
      noCookiesReset: true,   // a signed-in user stays signed in between page views
      scenarios: {
        students: { executor: 'ramping-vus', startVUs: 0, stages: ramp(studentTarget), gracefulRampDown: '5s', gracefulStop: '10s', exec: 'student' },
        staff: { executor: 'ramping-vus', startVUs: 0, stages: ramp(staffTarget), gracefulRampDown: '5s', gracefulStop: '10s', exec: 'staff' },
      },
      thresholds: Object.assign({
        http_req_failed: ['rate<0.01'],
        'http_req_duration{kind:read}': ['p(95)<500'],
        'http_req_duration{phase:hold}': ['max>=0'],
        'http_req_duration{phase:ramp}': ['max>=0'],
      }, perPage()),
      summaryTrendStats: ['avg', 'min', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
    };

// A threshold that always passes, one per page name: it makes k6 keep separate timings for that page.
function perPage() {
  const names = ['GET login page', 'POST login', 'student dashboard', 'student exam forms', 'student marksheet', 'student admit cards',
    'student notices', 'student subjects', 'student profile', 'student payment history', 'staff dashboard', 'students search (paged)',
    'students list (paged)', 'exam forms list', 'exam forms search', 'admissions list', 'admissions search', 'results list', 'results search',
    'exam schedules list', 'programs list', 'colleges list', 'subjects search', 'academic years', 'semesters list', 'admit cards (staff)', 'exam forms export csv'];
  const t = {};
  for (const n of names) t[`http_req_duration{name:${n}}`] = ['max>=0'];
  return t;
}

function regNo(i) {
  const m = i % 8;
  const cohort = m < 4 ? 2023 : m < 6 ? 2024 : m === 6 ? 2025 : 2026;
  return `LT-${cohort}-${String(i).padStart(6, '0')}`;
}

function record(res) {
  if (res.status === 429) throttled.add(1);
  if (res.status >= 500) serverErrors.add(1);
  if (res.status === 0) timeouts.add(1);
}

function signIn(user) {
  const page = http.get(`${BASE}/Identity/Account/Login`, { tags: { name: 'GET login page', kind: 'login', phase: phase() } });
  record(page);
  const m = page.body ? page.body.match(/name="__RequestVerificationToken" type="hidden" value="([^"]+)"/) : null;
  if (!m) { loginOk.add(false); return false; }
  const started = Date.now();
  const res = http.post(`${BASE}/Identity/Account/Login`,
    { 'Input.EmailOrRegNumber': user, 'Input.Password': PASSWORD, 'Input.RememberMe': 'false', __RequestVerificationToken: m[1] },
    { redirects: 0, tags: { name: 'POST login', kind: 'login', phase: phase() } });
  record(res);
  loginTime.add(Date.now() - started);
  const ok = res.status === 302 && String(res.headers['Location'] || '').indexOf('/Dashboard') >= 0;
  loginOk.add(ok);
  return ok;
}

function view(path, name, kind) {
  const res = http.get(`${BASE}${path}`, { tags: { name, kind: kind || 'read', phase: phase() } });
  record(res);
  // A page that bounces to the sign-in or access-denied page is a failure for this workload.
  const good = res.status === 200 && res.url.indexOf('/Account/Login') < 0 && res.url.indexOf('AccessDenied') < 0;
  if (!good) {
    pageErrors.add(1, { page: name });
    if (__ENV.DEBUG_FAIL && failLogged++ < 3) console.warn(`FAIL ${name} status=${res.status} url=${res.url} err=${res.error || ''}`);
  }
  check(res, { 'page ok': () => good });
  return res;
}

const think = () => sleep(2 + Math.random() * 4);
let failLogged = 0;
let signedIn = false;

const studentPages = [
  [25, `${T}/Dashboard/Index`, 'student dashboard'],
  [25, `${T}/Students/StudentDashboard/ExamForms`, 'student exam forms'],
  [15, `${T}/Students/StudentDashboard/Marksheet`, 'student marksheet'],
  [10, `${T}/Students/StudentDashboard/AdmitCards`, 'student admit cards'],
  [8, `${T}/Students/StudentDashboard/Notices`, 'student notices'],
  [7, `${T}/Students/StudentDashboard/MySubjects`, 'student subjects'],
  [5, `${T}/Profile`, 'student profile'],
  [5, `${T}/Students/StudentDashboard/PaymentHistory`, 'student payment history'],
];
const names = ['Sita', 'Ram', 'Joshi', 'Bhatta', 'Maya', 'Thapa', 'Kiran', 'Chand', 'Anita', 'Saud'];
const pick = (arr) => arr[Math.floor(Math.random() * arr.length)];
const page = (max) => 1 + Math.floor(Math.random() * max);

function weighted(pages) {
  let r = Math.random() * 100;
  for (const p of pages) { if ((r -= p[0]) < 0) return p; }
  return pages[0];
}

export function student() {
  if (!signedIn) {
    // Spread the identities so one test does not reuse the same few accounts.
    const i = ((exec.vu.idInTest * 7919) % STUDENTS) + 1;
    signedIn = signIn(regNo(i));
    if (!signedIn) { sleep(5); return; }
    view(`${T}/Dashboard/Index`, 'student dashboard');
    think();
  }
  const p = weighted(studentPages);
  view(p[1], p[2]);
  think();
}

export function staff() {
  // 110 staff identities: 10 super admins and 5 college admins for each of the 20 colleges.
  const k = exec.vu.idInTest % 110;
  const superAdmin = k < 10;
  if (!signedIn) {
    const c = COLLEGES[(k - 10) % COLLEGES.length], n = Math.floor((k - 10) / COLLEGES.length) + 1;
    signedIn = signIn(superAdmin ? `ltsuper${k + 1}@loadtest.invalid` : (n === 1 ? `ltcollege${c}@loadtest.invalid` : `ltcollege${c}-${n}@loadtest.invalid`));
    if (!signedIn) { sleep(5); return; }
    view(`${T}/Dashboard/Index`, 'staff dashboard');
    think();
  }
  const r = Math.random() * 100;
  if (superAdmin && r < 35) {
    const term = Math.random() < 0.5 ? '' : encodeURIComponent(pick(names));
    view(`${T}/Students/StudentRegistrations/GetPagedData?searchTerm=${term}&page=${page(40)}&pageSize=10`, term ? 'students search (paged)' : 'students list (paged)');
  } else if (r < 12) view(`${T}/Dashboard/Index`, 'staff dashboard');
  else if (r < 30) view(`${T}/Exams/ExamRegistrations?page=${page(50)}&pageSize=10`, 'exam forms list');
  else if (r < 38) view(`${T}/Exams/ExamRegistrations?search=${pick(names)}&page=1&pageSize=10`, 'exam forms search');
  else if (r < 52) view(`${T}/Students/StudentAdmissions?page=${page(50)}&pageSize=10`, 'admissions list');
  else if (r < 60) view(`${T}/Students/StudentAdmissions?search=${pick(names)}&page=1&pageSize=10`, 'admissions search');
  else if (r < 68) view(`${T}/Exams/ResultRecords?page=${page(50)}&pageSize=10`, 'results list');
  else if (r < 73) view(`${T}/Exams/ResultRecords?search=LT-2023-00${page(9)}&page=1&pageSize=10`, 'results search');
  else if (r < 79) view(`${T}/Exams/ExamSchedules?page=${page(20)}&pageSize=10`, 'exam schedules list');
  else if (r < 82) view(`${T}/Core/Programs?page=1&pageSize=10`, 'programs list');
  // The college list is open to the exam office only; a college admin opens the program list instead.
  else if (r < 84) superAdmin ? view(`${T}/Colleges/Colleges?page=1&pageSize=10`, 'colleges list') : view(`${T}/Core/Programs?page=1&pageSize=10`, 'programs list');
  else if (r < 89) view(`${T}/Subjects/SubjectCatalogs?search=Subject%20${page(40)}&page=1&pageSize=10`, 'subjects search');
  else if (r < 93) view(`${T}/Core/AcademicYears`, 'academic years');
  else if (r < 96) view(`${T}/Core/Semesters?page=1&pageSize=10`, 'semesters list');
  else if (r < 99) view(`${T}/Exams/AdmitCards`, 'admit cards (staff)');
  else view(`${T}/Exams/ExamRegistrations/ExportToCsv?examScheduleId=${page(800)}`, 'exam forms export csv', 'export');
  think();
}

// Sign-in storm: every iteration is a different student signing in and opening the dashboard.
export function loginOnly() {
  const i = ((exec.scenario.iterationInTest * 7919) % STUDENTS) + 1;
  http.cookieJar().clear(BASE);
  if (signIn(regNo(i))) view(`${T}/Dashboard/Index`, 'student dashboard');
}

export function handleSummary(data) {
  const out = __ENV.OUT || 'summary.json';
  const m = data.metrics;
  const v = (name, key) => (m[name] && m[name].values[key] !== undefined ? m[name].values[key] : null);
  const f = (x) => (x === null ? 'n/a' : x.toFixed(1));
  const lines = [
    `mode=${MODE} vus=${MODE === 'login' ? 'n/a' : VUS} rate=${MODE === 'login' ? RATE : 'n/a'}`,
    `requests=${v('http_reqs', 'count')} rps=${f(v('http_reqs', 'rate'))} failed=${(100 * (v('http_req_failed', 'rate') || 0)).toFixed(2)}%`,
    `all     ms: p50=${f(v('http_req_duration', 'med'))} p95=${f(v('http_req_duration', 'p(95)'))} p99=${f(v('http_req_duration', 'p(99)'))} max=${f(v('http_req_duration', 'max'))}`,
    `reads   ms: p50=${f(v('http_req_duration{kind:read}', 'med'))} p95=${f(v('http_req_duration{kind:read}', 'p(95)'))} p99=${f(v('http_req_duration{kind:read}', 'p(99)'))}`,
    `hold    ms: p50=${f(v('http_req_duration{phase:hold}', 'med'))} p95=${f(v('http_req_duration{phase:hold}', 'p(95)'))} p99=${f(v('http_req_duration{phase:hold}', 'p(99)'))}   (after every user has arrived)`,
    `login   ms: p50=${f(v('login_duration', 'med'))} p95=${f(v('login_duration', 'p(95)'))} p99=${f(v('login_duration', 'p(99)'))} ok=${(100 * (v('login_ok', 'rate') || 0)).toFixed(1)}%`,
    `page_errors=${v('page_errors', 'count') || 0} http_5xx=${v('http_5xx', 'count') || 0} http_429=${v('http_429', 'count') || 0} timeouts=${v('request_timeouts', 'count') || 0} checks_ok=${(100 * (v('checks', 'rate') || 0)).toFixed(2)}%`,
  ];
  const pages = Object.keys(m).filter((k) => k.indexOf('http_req_duration{name:') === 0).map((k) => ({
    page: k.slice('http_req_duration{name:'.length, -1), p50: m[k].values.med, p95: m[k].values['p(95)'], p99: m[k].values['p(99)'], max: m[k].values.max,
  })).sort((a, b) => b.p95 - a.p95);
  const pageLines = pages.map((x) => `  ${x.page.padEnd(26)} p50=${f(x.p50).padStart(8)} p95=${f(x.p95).padStart(8)} p99=${f(x.p99).padStart(8)} max=${f(x.max).padStart(8)}`);
  return { [out]: JSON.stringify(data, null, 1), [out.replace(/\.json$/, '.pages.txt')]: pageLines.join('\n') + '\n', stdout: lines.join('\n') + '\n' };
}
