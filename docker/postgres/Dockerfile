FROM postgres:16-alpine

COPY entrypoint.sh /usr/local/bin/blunderz-postgres-entrypoint.sh
RUN chmod +x /usr/local/bin/blunderz-postgres-entrypoint.sh

ENTRYPOINT ["blunderz-postgres-entrypoint.sh"]
CMD ["postgres"]
