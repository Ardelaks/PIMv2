/** @type {import('tailwindcss').Config} */
module.exports = {
  content: ["./PIM.Frontend/wwwroot/**/*.{html,js}"],
  theme: {
    extend: {
      colors: {
        tc: {
          bg: '#1e293b',
          panel: '#0f172a',
          border: '#334155',
          accent: '#3b82f6',
          select: '#1d4ed8',
          hover: '#334155'
        }
      }
    },
  },
  plugins: [],
}
