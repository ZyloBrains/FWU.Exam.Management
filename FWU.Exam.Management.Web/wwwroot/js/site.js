// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Write your JavaScript code.

// Escapes a value before it is placed in HTML that script builds as a string
// (innerHTML, jQuery .html()/.append(), template literals). Names, emails and other
// text typed by students or applicants reach admin pages this way; unescaped, a value
// such as <img src=x onerror=...> would run as script in the admin's session.
// Use it on every value that is not markup you wrote yourself:
//     `<td>${esc(item.fullName || '-')}</td>`
// It is safe for element text and for quoted attribute values. It is not enough for a
// value placed inside inline JavaScript (onclick="f('...')"): pass those through a
// data- attribute instead.
window.esc = function (value) {
    return String(value == null ? '' : value).replace(/[&<>"'`=\/]/g, function (c) {
        return '&#' + c.charCodeAt(0) + ';';
    });
};
