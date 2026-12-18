const fs = require("node:fs");
fs.copyFileSync("index.html", "dist/index.html");
fs.copyFileSync("../docs/lucy.svg", "dist/lucy.svg");
