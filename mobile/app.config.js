const { existsSync } = require('fs');
const { join } = require('path');

// app.json is the configuration; only what depends on a file of the build machine is here. Push notifications on Android (OD-172) need the
// app's Firebase file: without it the app builds and works, and receives none.
module.exports = ({ config }) =>
  existsSync(join(__dirname, 'google-services.json')) ? { ...config, android: { ...config.android, googleServicesFile: './google-services.json' } } : config;
