(function () {
    "use strict";
    var application = document.getElementById("app");
    if (!application) return;
    var configuration = JSON.parse(application.getAttribute("data-scalar-config"));
    window.Scalar.createApiReference("#app", configuration);
}());
